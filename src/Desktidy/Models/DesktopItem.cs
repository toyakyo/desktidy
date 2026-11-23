namespace Desktidy.Models;

public class DesktopItem
{
    public string Name { get; init; } = "";
    public string Path { get; init; } = "";
    public string? Target { get; init; }
    public bool IsFolder { get; init; }
    public string Category { get; set; } = "";
}
