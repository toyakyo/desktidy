using System.Windows;

namespace Desktidy;

public partial class RenameDialog : Window
{
    public string? Result { get; private set; }

    public RenameDialog(string prompt, string current)
    {
        InitializeComponent();
        Prompt.Text = prompt;
        Input.Text = current;
        Ok.Click += (_, _) => { Result = Input.Text.Trim(); DialogResult = true; };
        Loaded += (_, _) => { Activate(); Input.Focus(); Input.SelectAll(); };
    }

    /// <summary>顯示對話框；取消或空白回傳 null。</summary>
    public static string? Ask(string prompt, string current)
    {
        var dlg = new RenameDialog(prompt, current);
        return dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.Result) ? dlg.Result : null;
    }
}
