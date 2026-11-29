using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using TaskDock.Services;

namespace TaskDock.Desktop;

public partial class DeskTodo : UserControl
{
    private readonly Settings _settings;
    private readonly ObservableCollection<TodoItem> _items;

    public DeskTodo(Settings settings)
    {
        InitializeComponent();
        _settings = settings;
        _items = new ObservableCollection<TodoItem>(settings.Todos);
        List.ItemsSource = _items;
        UpdateCount();
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var text = InputDialog.Ask("To-do", "Neue Aufgabe:", "");
        if (string.IsNullOrWhiteSpace(text)) return;
        _items.Add(new TodoItem { Text = text.Trim() });
        Save();
    }

    private void Toggle_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not TodoItem item) return;
        item.Done = !item.Done;
        Save();
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not TodoItem item) return;
        _items.Remove(item);
        Save();
    }

    private void Save()
    {
        _settings.Todos = _items.ToList();
        _settings.Save();
        UpdateCount();
    }

    private void UpdateCount()
    {
        int open = _items.Count(i => !i.Done);
        CountText.Text = _items.Count == 0 ? "" : open == 0 ? "alles erledigt" : $"{open} offen";
        EmptyText.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_items.Count == 0) EmptyText.Text = "Noch keine Aufgaben";
    }
}
