using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using CursorClip.App.Services;
using CursorClip.Core.Contracts;
using CursorClip.Core.Models;
using Button = System.Windows.Controls.Button;
using TextBox = System.Windows.Controls.TextBox;

namespace CursorClip.App.Settings;

public partial class SnippetManagerDialog : Window
{
    private readonly AppServices services;
    private ISnippetRepository Repository => services.SnippetRepository;
    private IReadOnlyList<SnippetItem> items = [];
    private SnippetFolder? filter;
    private SnippetItem? editing;
    private string? imagePath;
    private byte[]? pendingImage;
    private bool selecting;
    private SnippetItem? baseline;

    public SnippetManagerDialog(AppServices services)
    {
        this.services = services;
        InitializeComponent();
        Kind.ItemsSource = new[] { "テキスト / テンプレート", "画像" };
    }

    private async void OnLoaded(object sender, RoutedEventArgs e) =>
        await DialogActions.Run(this, () => Reload());

    private async Task Reload(string? folderId = null, string? snippetId = null)
    {
        var folders = await Repository.GetFoldersAsync();
        items = await Repository.GetSnippetsAsync();
        selecting = true;
        try
        {
            Folders.ItemsSource = folders.Prepend(new SnippetFolder { Name = "すべて", Id = "" }).ToArray();
            Destination.ItemsSource = folders.Prepend(new SnippetFolder { Name = "未分類", Id = "" }).ToArray();
            Folders.SelectedItem = folders.FirstOrDefault(f => f.Id == folderId) ?? Folders.Items[0];
            ShowFolder(snippetId);
        }
        finally { selecting = false; }
    }

    private void ShowFolder(string? snippetId)
    {
        filter = Folders.SelectedItem as SnippetFolder;
        RenameButton.IsEnabled = RemoveButton.IsEnabled = Folders.SelectedIndex > 0;
        var visible = items.Where(s => Folders.SelectedIndex == 0 || s.FolderId == filter?.Id).ToArray();
        Snippets.ItemsSource = visible;
        Snippets.SelectedItem = visible.FirstOrDefault(s => s.Id == snippetId) ?? visible.FirstOrDefault();
        Edit(Snippets.SelectedItem as SnippetItem);
    }

    private void Edit(SnippetItem? item)
    {
        editing = item;
        DeleteButton.IsEnabled = item != null;
        SnippetTitle.Text = item?.Title ?? "";
        Alias.Text = item?.ShortcutAlias ?? "";
        string? id = item == null ? filter?.Id : item.FolderId;
        Destination.SelectedItem = Destination.Items.Cast<SnippetFolder>().FirstOrDefault(f => f.Id == id) ?? Destination.Items[0];
        Kind.SelectedIndex = item?.ContentType == ClipboardContentType.Image ? 1 : 0;
        Body.Text = item?.TextContent ?? "";
        pendingImage = null;
        imagePath = item?.ImagePath;
        Thumbnail.Source = null;
        ImageStatus.Text = "";
        if (imagePath != null && Kind.SelectedIndex == 1)
        {
            try
            {
                using var stream = File.OpenRead(imagePath);
                Preview(stream, imagePath);
            }
            catch (Exception) { ImageStatus.Text = "画像を表示できません。ファイルを選び直してください。"; }
        }
        baseline = Draft(item ?? new SnippetItem());
    }

    private SnippetItem Draft(SnippetItem source) => source with
    {
        Title = SnippetTitle.Text,
        FolderId = Destination.SelectedIndex > 0 ? ((SnippetFolder)Destination.SelectedItem).Id : null,
        ShortcutAlias = Alias.Text,
        ContentType = Kind.SelectedIndex == 1 ? ClipboardContentType.Image : ClipboardContentType.Text,
        TextContent = Body.Text,
        ImagePath = imagePath
    };

    private bool CanDiscard() => baseline == null || (pendingImage == null && Draft(baseline) == baseline)
        || DialogActions.Confirm(this, "未保存の変更を破棄しますか？");

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!IsEnabled || !CanDiscard()) e.Cancel = true;
        base.OnClosing(e);
    }

    private void FolderChanged(object sender, SelectionChangedEventArgs e)
    {
        if (selecting) return;
        selecting = true;
        try
        {
            if (CanDiscard()) ShowFolder(null);
            else Folders.SelectedItem = filter;
        }
        finally { selecting = false; }
    }

    private void SnippetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (selecting) return;
        selecting = true;
        try
        {
            if (CanDiscard()) Edit(Snippets.SelectedItem as SnippetItem);
            else Snippets.SelectedItem = editing;
        }
        finally { selecting = false; }
    }

    private void NewSnippet(object sender, RoutedEventArgs e)
    {
        if (!CanDiscard()) return;
        selecting = true;
        Snippets.SelectedIndex = -1;
        selecting = false;
        Edit(null);
        SnippetTitle.Focus();
    }

    private async void AddFolder(object sender, RoutedEventArgs e) => await EditFolder(null);
    private async void RenameFolder(object sender, RoutedEventArgs e) => await EditFolder(filter);

    private async Task EditFolder(SnippetFolder? folder)
    {
        var input = new TextBox { Text = folder?.Name ?? "", Style = (Style)FindResource("DarkTextBoxStyle") };
        var ok = new Button { Content = "保存", IsDefault = true, Style = (Style)FindResource("AccentButtonStyle") };
        var cancel = new Button { Content = "キャンセル", IsCancel = true, Style = (Style)FindResource("DarkButtonStyle") };
        var buttons = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0),
            Children = { ok, cancel } };
        var dialog = new Window
        {
            Owner = this, Title = folder == null ? "新規フォルダ" : "名前変更",
            Width = 340, SizeToContent = SizeToContent.Height, Background = Background,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize,
            Content = new StackPanel { Margin = new Thickness(16), Children = { input, buttons } }
        };
        ok.Click += (_, _) => { if (!string.IsNullOrWhiteSpace(input.Text)) dialog.DialogResult = true; };
        dialog.Loaded += (_, _) => { input.Focus(); input.SelectAll(); };
        if (dialog.ShowDialog() != true || !CanDiscard()) return;
        await DialogActions.Run(this, async () =>
        {
            var saved = await Repository.UpsertFolderAsync((folder ?? new SnippetFolder()) with { Name = input.Text.Trim() });
            await Reload(saved.Id, editing?.Id);
        });
    }

    private async void DeleteFolder(object sender, RoutedEventArgs e)
    {
        if (filter is not { Id.Length: > 0 } folder || !CanDiscard() ||
            !DialogActions.Confirm(this, $"「{folder.Name}」を削除しますか？中のスニペットは未分類になります。")) return;
        await DialogActions.Run(this, async () =>
        {
            await Repository.DeleteFolderAsync(folder.Id);
            await Reload();
        });
    }

    private void KindChanged(object sender, SelectionChangedEventArgs e)
    {
        bool image = Kind.SelectedIndex == 1;
        TextEditor.Visibility = image ? Visibility.Collapsed : Visibility.Visible;
        ImageEditor.Visibility = image ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Insert(object sender, RoutedEventArgs e)
    {
        var token = (string)((Button)sender).Content;
        int position = Body.SelectionStart;
        Body.SelectedText = token;
        Body.Select(position + token.Length, 0);
        Body.Focus();
    }

    private void Detect(object sender, TextChangedEventArgs e)
    {
        Chips.Children.Clear();
        foreach (var field in services.TemplateEngine.ExtractPlaceholders(Body.Text))
        {
            Chips.Children.Add(new Border
            {
                Background = (System.Windows.Media.Brush)FindResource("BrushAccentTint"),
                Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(0, 0, 4, 4), CornerRadius = new CornerRadius(4),
                Child = new TextBlock { Text = "{{" + field.Name + "}}",
                    Foreground = (System.Windows.Media.Brush)FindResource(field.IsBuiltIn ? "BrushAccentSky" : "BrushAccentEmerald") }
            });
        }
    }

    private void Preview(Stream stream, string path)
    {
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.DecodePixelWidth = 360;
        bitmap.StreamSource = stream;
        bitmap.EndInit();
        bitmap.Freeze();
        Thumbnail.Source = bitmap;
        ImageStatus.Text = Path.GetFileName(path);
    }

    private async void PickImage(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "画像 (*.png;*.jpg;*.jpeg;*.bmp;*.gif)|*.png;*.jpg;*.jpeg;*.bmp;*.gif" };
        if (dialog.ShowDialog(this) != true) return;
        await DialogActions.Run(this, async () =>
        {
            var bytes = await File.ReadAllBytesAsync(dialog.FileName);
            using var stream = new MemoryStream(bytes);
            Preview(stream, dialog.FileName);
            pendingImage = bytes;
            imagePath = dialog.FileName;
        });
    }

    private async void Save(object sender, RoutedEventArgs e) => await DialogActions.Run(this, async () =>
    {
        var draft = Draft(editing ?? new SnippetItem());
        if (string.IsNullOrWhiteSpace(draft.Title)) throw new InvalidDataException("タイトルを入力してください。");
        if (draft.ContentType == ClipboardContentType.Image)
        {
            if (imagePath == null || Thumbnail.Source == null) throw new InvalidDataException("画像を選択してください。");
            if (pendingImage != null)
            {
                var blob = await services.BlobStore.SaveImageAsync(pendingImage, Path.GetExtension(imagePath).TrimStart('.'));
                imagePath = blob.ImagePath;
                pendingImage = null;
            }
            draft = draft with { ImagePath = imagePath, TextContent = "" };
        }
        else draft = draft with { ImagePath = null };
        var saved = await Repository.UpsertSnippetAsync(draft with { Title = draft.Title.Trim() });
        await Reload(Folders.SelectedIndex == 0 ? null : saved.FolderId, saved.Id);
    });

    private async void DeleteSnippet(object sender, RoutedEventArgs e)
    {
        if (editing is not { } item || !DialogActions.Confirm(this, $"「{item.Title}」を削除しますか？")) return;
        await DialogActions.Run(this, async () =>
        {
            await Repository.DeleteSnippetAsync(item.Id);
            await Reload(filter?.Id);
        });
    }

    private async void Export(object sender, RoutedEventArgs e) => await DialogActions.PickFile(this, services, true);
    private async void Import(object sender, RoutedEventArgs e)
    {
        if (CanDiscard()) await DialogActions.PickFile(this, services, false, () => Reload());
    }
    private void Dismiss(object sender, RoutedEventArgs e) => Close();
}
