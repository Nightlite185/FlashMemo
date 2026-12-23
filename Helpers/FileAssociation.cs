using Microsoft.Win32;
using System.Runtime.InteropServices;

namespace FlashMemo.Helpers;

internal static partial class FileAssociation
{
    private const string ProgId = "FlashMemo.FlamePackage";
    private const string Extension = ".flamePKG";
    private const string Software = @"HKEY_CURRENT_USER\Software";
    private const string Capabilities = @"Software\FlashMemo\Capabilities";
    private const int SHCNE_ASSOCCHANGED = 0x08000000;
    private const uint SHCNF_IDLIST = 0;

    public static void Register()
    {
        string exePath = Environment.ProcessPath
            ?? throw new InvalidOperationException("Executable path unavailable.");

        string progIdPath = $@"{Software}\Classes\{ProgId}";
        string capabilitiesPath = $@"HKEY_CURRENT_USER\{Capabilities}";

        // Define the friendly name Windows displays for this file type.
        Registry.SetValue(progIdPath, null, "FlashMemo Package");

        // Use the icon embedded in the executable for associated package files.
        Registry.SetValue($@"{progIdPath}\DefaultIcon",
            null, $"\"{exePath}\",0");

        // Tell Windows how to launch the executable with a selected package path.
        Registry.SetValue($@"{progIdPath}\shell\open\command",
            null, $"\"{exePath}\" \"%1\"");

        // List FlashMemo as an application that can open .flamePKG files.
        Registry.SetValue($@"{Software}\Classes\{Extension}\OpenWithProgIds",
            ProgId, "");

        // Set the default handler for the extension when Windows has no explicit user choice.
        Registry.SetValue($@"{Software}\Classes\{Extension}", null, ProgId);

        // Set the name displayed for FlashMemo in Default apps.
        Registry.SetValue(capabilitiesPath, "ApplicationName", "FlashMemo");

        // Describe FlashMemo to users selecting a default application.
        Registry.SetValue(capabilitiesPath, "ApplicationDescription", "FlashMemo flashcard application");

        // Advertise .flamePKG as a supported file type in Default apps.
        Registry.SetValue($@"{capabilitiesPath}\FileAssociations", Extension, ProgId);

        // Register the capabilities path so Windows can discover FlashMemo in Default apps.
        Registry.SetValue($@"{Software}\RegisteredApplications", "FlashMemo", Capabilities);

        SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
    }

    // Notifies the Windows Shell that file associations have changed so it refreshes its caches.
    [LibraryImport("shell32.dll")]
    private static partial void SHChangeNotify(
        int eventId, uint flags, IntPtr item1, IntPtr item2);
}