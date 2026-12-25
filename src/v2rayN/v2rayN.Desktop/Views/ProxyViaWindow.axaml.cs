using v2rayN.Desktop.Base;
using v2rayN.Desktop.ViewModels;

namespace v2rayN.Desktop.Views;

public partial class ProxyViaWindow : WindowBase<ProxyViaViewModel>
{
    public ProxyViaWindow()
    {
        InitializeComponent();
        btnCancel.Click += (_, _) => Close();
        Loaded += (_, _) => lstEntry.Focus();
        btnSearch.Click += (_, _) => OpenSearch();
        txtFilter.LostFocus += (_, _) => HideEmptySearch();
        txtFilter.KeyDown += TxtFilter_KeyDown;
        txtFilter.TextChanged += (_, _) =>
        {
            if (txtFilter.Text.IsNotEmpty()) txtFilter.IsVisible = true;
            else if (!txtFilter.IsKeyboardFocusWithin) txtFilter.IsVisible = false;
        };
        lstEntry.LoadingRow += (_, args) => StyleRow(args.Row);
        Closing += (_, args) => args.Cancel = ViewModel?.IsSaving == true && ViewModel.SavedChain == null;

        this.WhenActivated(disposables =>
        {
            this.Bind(ViewModel, vm => vm.SelectedSub, view => view.lstGroup.SelectedItem).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.SelectedRow, view => view.lstEntry.SelectedItem).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.SwapCmd, view => view.btnSwap).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.SaveCmd, view => view.btnSave).DisposeWith(disposables);
        });
    }

    // Group headers are labels: they are not clickable, and members take the group's tint like the main list.
    private static void StyleRow(DataGridRow row)
    {
        const string resource = "InlineGroupRowTint";
        var member = row.DataContext as ProxyViaMember;
        row.IsHitTestVisible = member is not { IsHeader: true };
        row.Classes.Set("groupHeader", member is { IsHeader: true });
        if (member?.GroupColor is { } hex && Color.TryParse(hex, out var color))
        {
            row.Resources[resource] = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(color, 0.03);
            row.Classes.Set("inlineGroupColor", true);
        }
        else if (row.Classes.Remove("inlineGroupColor"))
        {
            row.Resources.Remove(resource);
        }
    }

    // Same behaviour as the main list: a magnifier that turns into a search box, and back when empty.
    private void OpenSearch()
    {
        txtFilter.IsVisible = true;
        txtFilter.Focus();
    }

    private void HideEmptySearch()
    {
        if (!txtFilter.IsKeyboardFocusWithin && string.IsNullOrEmpty(txtFilter.Text)) txtFilter.IsVisible = false;
    }

    private void TxtFilter_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        txtFilter.Text = string.Empty;
        txtFilter.IsVisible = false;
        btnSearch.Focus();
        e.Handled = true;
    }
}
