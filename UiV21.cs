using System.Configuration;
internal static class UiV21 {
    internal static readonly bool Drafts=Enabled(nameof(Drafts)),LockOverrides=Enabled(nameof(LockOverrides)),ApplicationList=Enabled(nameof(ApplicationList)),Summary=Enabled(nameof(Summary)),ApplySettings=Enabled(nameof(ApplySettings)),Connections=Enabled(nameof(Connections)),ActivityFilters=Enabled(nameof(ActivityFilters)),Csv=Enabled(nameof(Csv)),ClientDetails=Enabled(nameof(ClientDetails));
    static bool Enabled(string name)=>!bool.TryParse(ConfigurationManager.AppSettings["UiV21."+name],out var value)||value;
    internal static readonly bool SignatureDialog=Enabled(nameof(SignatureDialog));
    internal static readonly bool InlinePin=Enabled(nameof(InlinePin));
    internal static readonly bool DeleteGuard=Enabled(nameof(DeleteGuard));
    internal static readonly bool KeyStates=Enabled(nameof(KeyStates));
    internal static readonly bool WaitCancel=Enabled(nameof(WaitCancel));
    internal static readonly bool ClearExport=Enabled(nameof(ClearExport));
}
