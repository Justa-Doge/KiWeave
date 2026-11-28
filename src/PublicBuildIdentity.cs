using System;

namespace FunctionRowRemapper
{
    internal static class KiWeaveBuildIdentity
    {
        internal const string CurrentVersion = "1.0.0-beta.5";
        internal const string ToastStyleLabel = "KiWeave (Beta)";

        internal static string ToastStyleLabelFor(string version)
        {
            if (version != null && version.IndexOf("-alpha.", StringComparison.OrdinalIgnoreCase) >= 0) return "KiWeave (Alpha)";
            if (version != null && version.IndexOf("-beta.", StringComparison.OrdinalIgnoreCase) >= 0) return "KiWeave (Beta)";
            return "KiWeave";
        }
    }
}
