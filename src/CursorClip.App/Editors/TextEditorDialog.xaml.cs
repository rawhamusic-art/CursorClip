using System.Windows;
using System.Windows.Input;
using CursorClip.Core.Models;
using CursorClip.App.Services;

namespace CursorClip.App.Editors;

public partial class TextEditorDialog : Window
{
    public TextEditDialogResult? Result { get; private set; }

    public TextEditorDialog(string initialText, string title = "テキストを編集")
    {
        InitializeComponent();
        Title = title;
        Editor.Text = initialText;
        Editor.TextChanged += (_, _) => UpdateCount();
        UpdateCount();
        Loaded += (_, _) => Editor.Focus();
    }

    private void MoveWindow(object sender, MouseButtonEventArgs e) => DragMove();

    private void UpdateCount()
    {
        var text = Editor.Text;
        Count.Text = $"{text.Length:N0} 文字   /   {text.ReplaceLineEndings("\n").Count(c => c == '\n') + 1:N0} 行";
    }

    private void Transform(object sender, RoutedEventArgs e)
    {
        var text = Editor.Text;
        Editor.SelectAll();
        Editor.SelectedText = ((FrameworkElement)sender).Tag switch
        {
            "0" => text.Trim(),
            "1" => string.Join(Environment.NewLine, text.ReplaceLineEndings("\n").Split('\n')
                .Where(line => !string.IsNullOrWhiteSpace(line))),
            "2" => text.ReplaceLineEndings(" "),
            "3" => text.ToUpperInvariant(),
            _ => text.ToLowerInvariant()
        };
        Editor.Focus();
    }

    private void Paste(object sender, RoutedEventArgs e) => Accept(true);
    private void Copy(object sender, RoutedEventArgs e) => Accept(false);

    private void Accept(bool paste)
    {
        Result = new(Editor.Text, paste);
        DialogResult = true;
    }

    private void OnKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape) DialogResult = false;
        else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            Accept(true);
        }
    }
}
