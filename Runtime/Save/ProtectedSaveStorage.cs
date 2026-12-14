using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace ZeffStudio.Framework.Save
{
    /// <summary>
    /// Decorator over any <see cref="ISaveStorage"/> providing Encrypt-then-MAC protection
    /// using AES-256-CBC (random IV per write) and HMAC-SHA256 authentication.
    /// <para>
    /// Tampered payloads, truncated files, or wrong keys fail closed so <see cref="SaveService"/>
    /// automatically attempts <c>.bak</c> recovery instead of loading forged data.
    /// </para>
    /// </summary>
    public sealed class ProtectedSaveStorage : ISaveSlotEnumerableStorage
    {
        private const string EnvelopePrefix = "ZSF1|";
        private const int IvSize = 16;
        private const int MacSize = 32;

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private readonly ISaveStorage _inner;
        private readonly byte[] _encKey;
        private readonly byte[] _macKey;
        private readonly bool _allowPlaintextFallback;

        public ISaveStorage InnerStorage => _inner;

        public ProtectedSaveStorage(
            ISaveStorage inner,
            string secretPassphrase,
            bool allowPlaintextFallback = false)
            : this(inner, DeriveBytesFromPassphrase(secretPassphrase), allowPlaintextFallback)
        {
        }

        public ProtectedSaveStorage(
            ISaveStorage inner,
            byte[] masterKey,
            bool allowPlaintextFallback = false)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            if (masterKey == null || masterKey.Length < 16)
            {
                throw new ArgumentException("Master key must be at least 16 bytes.", nameof(masterKey));
            }

            _encKey = DeriveSubKey(masterKey, "ZeffSave.Enc.v1:");
            _macKey = DeriveSubKey(masterKey, "ZeffSave.Mac.v1:");
            _allowPlaintextFallback = allowPlaintextFallback;
        }

        public bool Exists(string slotKey) => _inner.Exists(slotKey);

        public bool TryReadPrimary(string slotKey, out string content, out string error)
        {
            if (!_inner.TryReadPrimary(slotKey, out string raw, out error))
            {
                content = null;
                return false;
            }

            return TryUnprotect(raw, out content, out error);
        }

        public bool TryReadBackup(string slotKey, out string content, out string error)
        {
            if (!_inner.TryReadBackup(slotKey, out string raw, out error))
            {
                content = null;
                return false;
            }

            return TryUnprotect(raw, out content, out error);
        }

        public void WriteAtomic(string slotKey, string content)
        {
            if (content == null)
            {
                throw new ArgumentNullException(nameof(content));
            }

            string protectedContent = Protect(content);
            _inner.WriteAtomic(slotKey, protectedContent);
        }

        public bool Delete(string slotKey) => _inner.Delete(slotKey);

        public IReadOnlyList<string> EnumerateSlotKeys()
        {
            if (_inner is ISaveSlotEnumerableStorage enumerable)
            {
                return enumerable.EnumerateSlotKeys();
            }

            return Array.Empty<string>();
        }

        public bool TryGetLastModifiedUtc(string slotKey, out DateTime lastModifiedUtc)
        {
            if (_inner is ISaveSlotEnumerableStorage enumerable)
            {
                return enumerable.TryGetLastModifiedUtc(slotKey, out lastModifiedUtc);
            }

            lastModifiedUtc = default;
            return false;
        }

        private string Protect(string plaintext)
        {
            byte[] plainBytes = Utf8NoBom.GetBytes(plaintext);
            byte[] iv = new byte[IvSize];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(iv);
            }

            byte[] cipherBytes;
            using (Aes aes = Aes.Create())
            {
                aes.KeySize = 256;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                aes.Key = _encKey;
                aes.IV = iv;

                using (var ms = new MemoryStream())
                using (var cs = new CryptoStream(ms, aes.CreateEncryptor(), CryptoStreamMode.Write))
                {
                    cs.Write(plainBytes, 0, plainBytes.Length);
                    cs.FlushFinalBlock();
                    cipherBytes = ms.ToArray();
                }
            }

            byte[] ivAndCipher = new byte[IvSize + cipherBytes.Length];
            Buffer.BlockCopy(iv, 0, ivAndCipher, 0, IvSize);
            Buffer.BlockCopy(cipherBytes, 0, ivAndCipher, IvSize, cipherBytes.Length);

            byte[] mac;
            using (var hmac = new HMACSHA256(_macKey))
            {
                mac = hmac.ComputeHash(ivAndCipher);
            }

            byte[] combined = new byte[ivAndCipher.Length + MacSize];
            Buffer.BlockCopy(ivAndCipher, 0, combined, 0, ivAndCipher.Length);
            Buffer.BlockCopy(mac, 0, combined, ivAndCipher.Length, MacSize);

            return EnvelopePrefix + Convert.ToBase64String(combined);
        }

        private bool TryUnprotect(string raw, out string plaintext, out string error)
        {
            if (string.IsNullOrEmpty(raw))
            {
                plaintext = null;
                error = "Encrypted save payload is empty.";
                return false;
            }

            if (!raw.StartsWith(EnvelopePrefix, StringComparison.Ordinal))
            {
                if (_allowPlaintextFallback)
                {
                    plaintext = raw;
                    error = null;
                    return true;
                }

                plaintext = null;
                error = "Save payload is missing expected ZSF1 encryption header.";
                return false;
            }

            byte[] combined;
            try
            {
                combined = Convert.FromBase64String(raw.Substring(EnvelopePrefix.Length));
            }
            catch (FormatException)
            {
                plaintext = null;
                error = "Encrypted save payload is not valid Base64.";
                return false;
            }

            if (combined.Length < IvSize + 1 + MacSize)
            {
                plaintext = null;
                error = "Encrypted save payload is truncated.";
                return false;
            }

            int dataLength = combined.Length - MacSize;
            byte[] providedMac = new byte[MacSize];
            Buffer.BlockCopy(combined, dataLength, providedMac, 0, MacSize);

            byte[] computedMac;
            using (var hmac = new HMACSHA256(_macKey))
            {
                computedMac = hmac.ComputeHash(combined, 0, dataLength);
            }

            if (!FixedTimeEquals(providedMac, computedMac))
            {
                plaintext = null;
                error = "Save HMAC verification failed (file tampered or wrong key).";
                return false;
            }

            try
            {
                byte[] iv = new byte[IvSize];
                Buffer.BlockCopy(combined, 0, iv, 0, IvSize);

                int cipherLength = dataLength - IvSize;
                using (Aes aes = Aes.Create())
                {
                    aes.KeySize = 256;
                    aes.Mode = CipherMode.CBC;
                    aes.Padding = PaddingMode.PKCS7;
                    aes.Key = _encKey;
                    aes.IV = iv;

                    using (var ms = new MemoryStream(combined, IvSize, cipherLength))
                    using (var cs = new CryptoStream(ms, aes.CreateDecryptor(), CryptoStreamMode.Read))
                    using (var reader = new StreamReader(cs, Utf8NoBom))
                    {
                        plaintext = reader.ReadToEnd();
                        error = null;
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                plaintext = null;
                error = $"Save decryption failed: {ex.Message}";
                return false;
            }
        }

        private static byte[] DeriveBytesFromPassphrase(string secretPassphrase)
        {
            if (string.IsNullOrEmpty(secretPassphrase))
            {
                throw new ArgumentException("Secret passphrase cannot be null or empty.", nameof(secretPassphrase));
            }

            return Utf8NoBom.GetBytes(secretPassphrase);
        }

        private static byte[] DeriveSubKey(byte[] masterKey, string label)
        {
            byte[] labelBytes = Utf8NoBom.GetBytes(label);
            byte[] input = new byte[labelBytes.Length + masterKey.Length];
            Buffer.BlockCopy(labelBytes, 0, input, 0, labelBytes.Length);
            Buffer.BlockCopy(masterKey, 0, input, labelBytes.Length, masterKey.Length);

            using (SHA256 sha = SHA256.Create())
            {
                return sha.ComputeHash(input);
            }
        }

        private static bool FixedTimeEquals(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length)
            {
                return false;
            }

            int diff = 0;
            for (int i = 0; i < a.Length; i++)
            {
                diff |= a[i] ^ b[i];
            }

            return diff == 0;
        }
    }
}
