using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using TaskDock.Native;
using TaskDock.Services;

namespace TaskDock.Search;

/// <summary>Schnellsuche: Apps starten, zu Fenstern wechseln, Einstellungen öffnen, rechnen, im Web suchen.</summary>
public partial class SearchWindow : Window
{
    private readonly SearchIndex _index = new();
    private readonly Settings _settings;
    private readonly Action _openSettings;
    private List<SearchResult> _results = new();
    private int _selected;
    private bool _closing;

    internal SearchWindow(Settings settings, Action openSettings)
    {
        _settings = settings;
        _openSettings = openSettings;
        InitializeComponent();
        _index.Updated += () => { if (IsVisible) Refresh(); };
        Deactivated += (_, _) => HideSearch();
        SourceInitialized += (_, _) =>
        {
            // nicht in Alt+Tab
            var hwnd = new WindowInteropHelper(this).Handle;
            Win32.SetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE, new IntPtr(Win32.GetExStyle(hwnd) | Win32.WS_EX_TOOLWINDOW));
        };
    }

    public string HotkeyText { set => HotkeyHint.Text = value; }

    public void Toggle()
    {
        if (IsVisible) HideSearch();
        else ShowSearch();
    }

    public void ShowSearch(string? text = null)
    {
        _index.EnsureFresh();
        var area = SystemParameters.WorkArea; // Hauptbildschirm, geräteunabhängige Pixel
        Left = area.Left + (area.Width - Width) / 2;
        Top = area.Top + area.Height * 0.2;
        Query.Text = text ?? "";
        Refresh();
        Show();
        Activate();
        var hwnd = new WindowInteropHelper(this).Handle;
        Win32.SetForegroundWindow(hwnd);
        Query.Focus();
        Keyboard.Focus(Query);
        Query.SelectAll();
    }

    public void HideSearch()
    {
        if (_closing || !IsVisible) return;
        Hide();
    }

    /// <summary>Testmodus: Treffer für einen Suchbegriff berechnen, ohne das Fenster zu zeigen.</summary>
    internal async Task<List<SearchResult>> TestSearchAsync(string query)
    {
        _index.EnsureFresh();
        for (int i = 0; i < 60; i++)
        {
            await Task.Delay(250);
            var r = _index.Search(query, _settings, _openSettings);
            if (r.Any(x => x.Kind == ResultKind.App) || i > 30) return r;
        }
        return _index.Search(query, _settings, _openSettings);
    }

    internal FrameworkElement Frame_ => Frame;

    internal void ShowResultsForSnapshot(string query, List<SearchResult> results)
    {
        Query.Text = query;
        Placeholder.Visibility = Visibility.Collapsed;
        SetResults(results);
    }

    // ------------------------------------------------------------------ Eingabe

    private void Query_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        Placeholder.Visibility = Query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Refresh();
    }

    private EverythingClient? _everything;
    private int _searchVersion;

    private void Refresh()
    {
        try
        {
            var results = _index.Search(Query.Text, _settings, _openSettings);
            SetResults(results);
            _ = AddFilesAsync(Query.Text, ++_searchVersion);
        }
        catch (Exception ex) { Log.Error("Schnellsuche", ex); }
    }

    /// <summary>Dateien und Ordner über Everything nachladen (kurz nach dem Tippen, ohne die Suche aufzuhalten).</summary>
    private async Task AddFilesAsync(string query, int version)
    {
        query = query.Trim();
        if (query.Length < 2 || SearchIndex.TryCalculate(query, out _)) return;
        await Task.Delay(120);
        if (version != _searchVersion) return;

        var files = new List<SearchResult>();
        if (EverythingClient.IsAvailable)
        {
            try
            {
                _everything ??= new EverythingClient();
                foreach (var item in await _everything.SearchAsync(query))
                {
                    var path = item.Path;
                    files.Add(new SearchResult
                    {
                        Key = "file:" + path,
                        Title = Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } n ? n : path,
                        Subtitle = Path.GetDirectoryName(path) ?? path,
                        Kind = ResultKind.File,
                        Glyph = item.IsFolder ? "" : "",
                        LoadIcon = () => Native.ShellInterop.GetShellIcon(path, 64),
                        Run = () => StartShell(path),
                    });
                }
            }
            catch (Exception ex) { Log.Error("Everything", ex); }
        }
        else if (_results.Count <= 1 && query.Length >= 3)
        {
            // Nichts gefunden und Everything fehlt: Hinweis, wie Dateien gefunden werden können
            var installed = EverythingClient.InstalledPath;
            files.Add(new SearchResult
            {
                Key = "everything",
                Title = installed != null ? "Everything starten für die Dateisuche" : "Dateien finden mit Everything",
                Subtitle = installed != null ? "Everything ist installiert, läuft aber nicht" : "Kostenloses Programm von voidtools – Klick öffnet die Webseite",
                Kind = ResultKind.Command,
                Glyph = "",
                Run = () => StartShell(installed ?? "https://www.voidtools.com/"),
            });
        }
        if (version != _searchVersion || files.Count == 0) return;

        // Vor der Websuche einfügen, Auswahl behalten
        var list = _results.ToList();
        int web = list.FindIndex(r => r.Kind == ResultKind.Web);
        list.InsertRange(web >= 0 ? web : list.Count, files);
        var selected = _selected;
        SetResults(list);
        Select(Math.Min(selected, list.Count - 1));
    }

    private static void StartShell(string target)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Error("Öffnen " + target, ex); }
    }

    private void SetResults(List<SearchResult> results)
    {
        _results = results;
        _selected = 0;
        for (int i = 0; i < _results.Count; i++) _results[i].IsSelected = i == 0;
        Results.ItemsSource = _results;
        var vis = _results.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Results.Visibility = vis;
        Divider.Visibility = vis;
    }

    private void Query_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                if (Query.Text.Length > 0) Query.Text = "";
                else HideSearch();
                e.Handled = true;
                break;
            case Key.Down:
                Select(_selected + 1);
                e.Handled = true;
                break;
            case Key.Up:
                Select(_selected - 1);
                e.Handled = true;
                break;
            case Key.Enter:
                if (_selected >= 0 && _selected < _results.Count) Execute(_results[_selected]);
                e.Handled = true;
                break;
        }
    }

    private void Select(int index)
    {
        if (_results.Count == 0) return;
        index = (index + _results.Count) % _results.Count;
        if (_selected >= 0 && _selected < _results.Count) _results[_selected].IsSelected = false;
        _selected = index;
        _results[index].IsSelected = true;
    }

    private void Row_MouseEnter(object sender, MouseEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is SearchResult r) Select(_results.IndexOf(r));
    }

    private void Row_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is SearchResult r) Execute(r);
    }

    private void Execute(SearchResult result)
    {
        if (result.Kind is ResultKind.App or ResultKind.Setting or ResultKind.File or ResultKind.Command)
        {
            _settings.SearchUsage[result.Key] = _settings.SearchUsage.GetValueOrDefault(result.Key) + 1;
            _settings.Save();
        }
        HideSearch();
        try { result.Run(); }
        catch (Exception ex) { Log.Error("Schnellsuche öffnen " + result.Title, ex); }
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        _closing = true;
        _everything?.Dispose();
        base.OnClosing(e);
    }
}
