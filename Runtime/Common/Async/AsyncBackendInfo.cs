namespace ZeffStudio.Framework.Common
{
    /// <summary>
    /// Reports which async backends are active under the current scripting define symbols.
    /// System.Threading.Tasks.Task is always available; UniTask extensions are gated behind
    /// <see cref="UniTaskDefineSymbol"/> and can be explicitly turned off via <see cref="DisableUniTaskDefineSymbol"/>.
    /// </summary>
    public static class AsyncBackendInfo
    {
        public const string UniTaskDefineSymbol = "ZEFF_UNITASK";
        public const string DisableUniTaskDefineSymbol = "ZEFF_DISABLE_UNITASK";

#if ZEFF_UNITASK && !ZEFF_DISABLE_UNITASK
        public const bool IsUniTaskEnabled = true;
        public const string Summary = "Task + UniTask (ZEFF_UNITASK active)";
#else
        public const bool IsUniTaskEnabled = false;
        public const string Summary = "Task only (ZEFF_UNITASK inactive)";
#endif
    }
}
