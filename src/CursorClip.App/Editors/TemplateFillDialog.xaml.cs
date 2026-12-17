using System.Windows;
using System.Windows.Input;
using CursorClip.Core.Models;
using CursorClip.App.Services;
using CursorClip.Core.Services;
using TextBox = System.Windows.Controls.TextBox;
using System.Windows.Controls;

namespace CursorClip.App.Editors;

public partial class TemplateFillDialog : Window
{
    public string? RenderedText { get; private set; }

    public TemplateFillDialog(SnippetItem snippet, TemplateEngine templateEngine, string? currentClipboardText = null)
    {
        InitializeComponent();
        var inputs = new Dictionary<string, TextBox>();
        void Render() => Preview.Text = templateEngine.Render(snippet.TextContent,
            inputs.ToDictionary(pair => pair.Key, pair => pair.Value.Text), currentClipboardText: currentClipboardText);

        foreach (var field in templateEngine.ExtractPlaceholders(snippet.TextContent).Where(p => !p.IsBuiltIn))
        {
            Fields.Children.Add(new TextBlock { Text = field.Name, Margin = new Thickness(0, 10, 0, 4) });
            var input = new TextBox { Text = field.DefaultValue ?? "" };
            inputs.Add(field.Name, input);
            Fields.Children.Add(input);
            input.TextChanged += (_, _) => Render();
        }
        Render();
        Loaded += (_, _) => inputs.Values.FirstOrDefault()?.Focus();
    }

    private void Paste(object sender, RoutedEventArgs e)
    {
        RenderedText = Preview.Text;
        DialogResult = true;
    }

    private void OnKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape) DialogResult = false;
        else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            Paste(sender, e);
        }
    }
}
