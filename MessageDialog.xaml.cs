using System.Windows;
using System.Windows.Media;

namespace Gta6SaudiLauncher;

public partial class MessageDialog : Window
{
    public MessageDialog()
    {
        InitializeComponent();
    }

    public static void Show(Window? owner, string title, string message, DialogKind kind = DialogKind.Warn)
    {
        var d = new MessageDialog();
        if (owner != null && owner.IsLoaded)
        {
            d.Owner = owner;
            d.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            d.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        d.Title = title;
        d.TitleText.Text = title;
        d.MessageText.Text = message;

        switch (kind)
        {
            case DialogKind.Error:
                d.IconBg.Background = (Brush)d.FindResource("DangerSoft");
                d.IconGlyph.Foreground = (Brush)d.FindResource("Danger");
                d.IconGlyph.Text = "\uE783";
                break;
            case DialogKind.Info:
                d.IconBg.Background = (Brush)d.FindResource("InfoSoft");
                d.IconGlyph.Foreground = (Brush)d.FindResource("Info");
                d.IconGlyph.Text = "\uE946";
                break;
            default:
                d.IconBg.Background = (Brush)d.FindResource("WarnSoft");
                d.IconGlyph.Foreground = (Brush)d.FindResource("Warn");
                d.IconGlyph.Text = "\uE7BA";
                break;
        }

        d.ShowDialog();
    }

    private void OkBtn_Click(object sender, RoutedEventArgs e) => Close();
}

public enum DialogKind
{
    Info,
    Warn,
    Error,
}
