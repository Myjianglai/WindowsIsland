using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Island.App.Providers;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private readonly Border _jiraMask = NewMask();
    private static Border NewMask() => new()
    {
        Background = new SolidColorBrush(Color.FromArgb(110,0,0,0)), IsVisible = false,
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch
    };

    private IDisposable JiraBusy(string message, Border? overlay = null, Control? target = null)
    {
        var mask = overlay ?? _jiraMask;
        var body = target ?? _scroll;
        mask.Child = Card(new StackPanel { Spacing = 8, Children =
            { Text(message), new ProgressBar { IsIndeterminate = true, Height = 4, Width = 200 } },
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });
        mask.Child.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center;
        mask.Child.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        mask.IsVisible = true;
        body.IsEnabled = false;
        return new BusyScope(() => { body.IsEnabled = true; mask.IsVisible = false; });
    }

    private sealed class BusyScope(Action close) : IDisposable
    {
        public void Dispose() => close();
    }

    private sealed class JiraPicker : StackPanel
    {
        private readonly List<JiraOption> _selected = [];
        private readonly AutoCompleteBox _input = new() { MinimumPrefixLength = 0, MaxDropDownHeight = 200,
            FilterMode = AutoCompleteFilterMode.Contains, MinWidth = 145 };
        private readonly WrapPanel _tags = new();
        private readonly bool _single;
        private readonly string _hint;
        private readonly bool _inline;
        private bool _changing;
        public string[] Values => _selected.Select(x => x.Id).ToArray();
        public string Initials => _selected.FirstOrDefault()?.Initials() ?? "";
        public void DisplayName(JiraOption user) => _input.Watermark=user.Label.Replace($" ({user.Id})",$" / {user.Id}");
        public bool Pending => !string.IsNullOrWhiteSpace(_input.Text);
        public event Action? Changed;
        public JiraPicker(string hint, bool single = false, bool inline = true)
        {
            _hint = hint;
            _inline = inline;
            _single = single;
            _input.Watermark = hint;
            Children.Add(_input);
            if (inline) Children.Add(_tags);
            _input.SelectionChanged += (_, _) =>
            {
                if (!_changing && _input.SelectedItem is JiraOption option)
                    Dispatcher.UIThread.Post(() => Pick(option));
            };
            _input.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter || !Pending) return;
                var query = _input.Text!.Trim();
                var options = _input.ItemsSource?.OfType<JiraOption>() ?? [];
                var match = _input.SelectedItem as JiraOption ??
                    options.FirstOrDefault(x => x.Id.Equals(query,StringComparison.OrdinalIgnoreCase)) ??
                    options.FirstOrDefault(x => x.Label.Contains(query,StringComparison.OrdinalIgnoreCase));
                if (match != null) { Pick(match); e.Handled = true; }
            };
        }

        public void Options(IEnumerable<JiraOption> options) => _input.ItemsSource = options.ToArray();
        public void Users(JiraClient client)
        {
            _input.MinimumPrefixLength = 1;
            _input.MinimumPopulateDelay = TimeSpan.FromMilliseconds(240);
            _input.AsyncPopulator = async (query,token) =>
            {
                try
                {
                    var users = await client.TaskUsers("customfield_10108", query ?? "");
                    return token.IsCancellationRequested ? [] : users;
                }
                catch (Exception) { return []; }
            };
        }
        private void Pick(JiraOption option)
        {
            if (_single) _selected.Clear();
            if (!_selected.Any(x => x.Id.Equals(option.Id,StringComparison.OrdinalIgnoreCase))) _selected.Add(option);
            Render();
        }
        public void Set(IEnumerable<JiraOption> values)
        {
            _selected.Clear();
            _selected.AddRange(values);
            Render();
        }
        private void Render()
        {
            _changing = true;
            _input.IsDropDownOpen = false;
            _input.SelectedItem = null;
            _input.Text = "";
            _input.Watermark = _inline || _selected.Count == 0 ? _hint :
                _selected.Count == 1 ? _selected[0].Label : $"已选 {_selected.Count} 项";
            ToolTip.SetTip(_input, string.Join("、",_selected.Select(x=>x.Label)));
            _changing = false;
            _tags.Children.Clear();
            if (_inline)
                foreach (var item in _selected)
                    _tags.Children.Add(Flat(item.Label+" ×", () => { _selected.Remove(item); Render(); }));
            Changed?.Invoke();
        }
    }
}
