namespace AdbToolbox.Models;

public class CommandSnippet
{
    public string Name { get; set; } = string.Empty;
    public string Command { get; set; } = string.Empty;
    public bool IsShell { get; set; } = true;
    public string Category { get; set; } = "常用";
}
