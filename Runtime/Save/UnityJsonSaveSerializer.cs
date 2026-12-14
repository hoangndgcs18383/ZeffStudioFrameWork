using System;
using UnityEngine;

namespace ZeffStudio.Framework.Save
{
    /// <summary>
    /// Default zero-dependency serializer backed by Unity's <see cref="JsonUtility"/>.
    /// </summary>
    public sealed class UnityJsonSaveSerializer : ISaveSerializer
    {
        public static readonly UnityJsonSaveSerializer Instance = new UnityJsonSaveSerializer();

        public string Serialize<T>(T value, bool prettyPrint = false)
        {
            if (value == null)
            {
                throw new ArgumentNullException(nameof(value));
            }

            return JsonUtility.ToJson(value, prettyPrint);
        }

        public bool TryDeserialize<T>(string json, out T value, out string error)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                value = default;
                error = "JSON payload is null or empty.";
                return false;
            }

            try
            {
                value = JsonUtility.FromJson<T>(json);
                if (value == null && !typeof(T).IsValueType)
                {
                    error = $"JsonUtility.FromJson<{typeof(T).Name}> returned null.";
                    return false;
                }

                error = null;
                return true;
            }
            catch (Exception ex)
            {
                value = default;
                error = ex.Message;
                return false;
            }
        }
    }
}
