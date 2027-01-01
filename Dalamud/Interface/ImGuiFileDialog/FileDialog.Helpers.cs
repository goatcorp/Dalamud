namespace Dalamud.Interface.ImGuiFileDialog;

/// <summary>
/// A file or folder picker.
/// </summary>
public partial class FileDialog
{
    private static string FormatModifiedDate(DateTime date)
    {
        return date.ToString("yyyy/MM/dd HH:mm");
    }
}
