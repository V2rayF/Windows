using Avalonia.Controls.Templates;
using Avalonia.Layout;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Views;

internal static class InlineGroupDialogs
{
    public static async Task<string?> RenameAsync(Window owner, string name)
    {
        var input = new TextBox { Text = name, PlaceholderText = InlineGroupStrings.EmptyNameHint, MaxLength = 120 };
        var dialog = CreateWindow(InlineGroupStrings.GroupName, 380, 160);
        var panel = new StackPanel { Spacing = 16, Margin = new Thickness(20) };
        panel.Children.Add(input);
        panel.Children.Add(Actions(() => dialog.Close(input.Text?.Trim() ?? string.Empty), () => dialog.Close(null)));
        dialog.Content = panel;
        dialog.Opened += (_, _) => { input.Focus(); input.SelectAll(); };
        return await dialog.ShowDialog<string?>(owner);
    }

    public static async Task<List<string>?> PickMembersAsync(Window owner, List<ProfileItem> profiles,
        List<string> existingMembers)
    {
        var candidates = profiles.Where(profile => !existingMembers.Contains(profile.IndexId)).ToList();
        var selected = new HashSet<string>();
        var search = new TextBox { PlaceholderText = ShellStrings.SearchServers };
        var list = new ListBox { Background = Brushes.Transparent, SelectionMode = SelectionMode.Multiple,
            ItemsSource = candidates, ItemTemplate = new FuncDataTemplate<ProfileItem>((profile, _) =>
            {
                if (profile == null) return null;
                var check = new CheckBox { Content = profile.Remarks, IsChecked = selected.Contains(profile.IndexId),
                    HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(4, 8) };
                check.IsCheckedChanged += (_, _) =>
                {
                    if (check.IsChecked == true) selected.Add(profile.IndexId);
                    else selected.Remove(profile.IndexId);
                };
                return check;
            }) };
        search.TextChanged += (_, _) => list.ItemsSource = candidates.Where(profile => string.IsNullOrWhiteSpace(search.Text)
            || profile.Remarks.Contains(search.Text, StringComparison.CurrentCultureIgnoreCase)).ToList();
        var dialog = CreateWindow(InlineGroupStrings.AddMembers, 480, 560);
        var panel = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(20), RowSpacing = 12 };
        panel.Children.Add(search);
        Grid.SetRow(list, 1);
        panel.Children.Add(list);
        var actions = Actions(() => dialog.Close(selected.ToList()), () => dialog.Close(null));
        Grid.SetRow(actions, 2);
        panel.Children.Add(actions);
        dialog.Content = panel;
        return await dialog.ShowDialog<List<string>?>(owner);
    }

    private static Window CreateWindow(string title, int width, int height) => new()
    {
        Title = title, Width = width, Height = height, MinWidth = width, MinHeight = height,
        WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false
    };

    private static StackPanel Actions(Action save, Action cancel)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right };
        var cancelButton = new Button { Content = InlineGroupStrings.Cancel, IsCancel = true };
        cancelButton.Click += (_, _) => cancel();
        var saveButton = new Button { Content = InlineGroupStrings.Save, IsDefault = true };
        saveButton.Click += (_, _) => save();
        panel.Children.Add(cancelButton);
        panel.Children.Add(saveButton);
        return panel;
    }
}
