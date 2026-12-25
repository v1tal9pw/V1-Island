namespace V1Island;

internal sealed partial class IslandWindow
{
    private TileEditor? tileEditor;

    internal void EditTiles()
    {
        tileEditor = new TileEditor(this);
        Open(Page.Dashboard);
    }

    private FrameworkElement TileEditorView(TileEditor editor)
    {
        editor.Tiles.Clear();
        editor.Frames.Clear();
        editor.Overlay = new Canvas { IsHitTestVisible = false, ClipToBounds = true };
        var body = DashboardView(0);
        var done = Ui.Button("Готово", () =>
        {
            prefs.AutoTiles = false;
            prefs.Order = editor.Order.ToList();
            foreach (var name in prefs.Order)
                if (LeftColumn(prefs, name) != editor.Left.Contains(name))
                {
                    if (!prefs.OppositeColumn.Add(name)) prefs.OppositeColumn.Remove(name);
                }
            Dismiss();
            settings?.ShowWidgets();
            settings?.Activate();
            ApplySettings();
        });
        Ui.Primary(done);
        var cancel = Ui.Button("Отмена", () => { Dismiss(); settings?.Activate(); });
        var header = Ui.Split(editor.Controls(), Ui.Row(cancel, done));
        DockPanel.SetDock(header, Dock.Top);
        var layout = new DockPanel
        {
            Margin = new Thickness(14, 12, 14, 11),
            Children = { header.WithMargin(new Thickness(0, 0, 0, 10)), body }
        };
        return new Grid { Children = { layout, editor.Overlay } };
    }

    // Work on a copy so Escape and outside clicks never save an unfinished layout.
    private sealed class TileEditor(IslandWindow owner)
    {
        internal readonly List<string> Left = owner.prefs.Order.Concat(Labels.Widgets).Distinct()
            .Where(n => Labels.Widgets.Contains(n) && LeftColumn(owner.prefs, n)).ToList();
        private readonly List<string> right = owner.prefs.Order.Concat(Labels.Widgets).Distinct()
            .Where(n => Labels.Widgets.Contains(n) && !LeftColumn(owner.prefs, n)).ToList();
        internal IEnumerable<string> Order => Left.Concat(right);
        internal readonly Dictionary<string, FrameworkElement> Tiles = [];
        internal readonly Dictionary<string, Border> Frames = [];
        private string? selected;
        private ScrollViewer? leftScroll, rightScroll;

        internal void RestoreScroll(ScrollViewer left, ScrollViewer rightView)
        {
            left.ScrollToVerticalOffset(leftScroll?.VerticalOffset ?? 0);
            rightView.ScrollToVerticalOffset(rightScroll?.VerticalOffset ?? 0);
            (leftScroll, rightScroll) = (left, rightView);
        }

        internal FrameworkElement Wrap(string name, FrameworkElement widget)
        {
            widget.IsHitTestVisible = false;
            KeyboardNavigation.SetTabNavigation(widget, KeyboardNavigationMode.None);
            var target = Ui.Button("Выбрать плитку " + name, () => Select(name));
            target.Content = null;
            target.ToolTip = null;
            target.Background = Brushes.Transparent;
            target.BorderBrush = Brushes.Transparent;
            target.Opacity = .55;
            target.Cursor = Cursors.Hand;
            target.MinHeight = target.MinWidth = 0;
            target.Margin = new Thickness(0);
            target.HorizontalAlignment = HorizontalAlignment.Stretch;
            target.VerticalAlignment = VerticalAlignment.Stretch;
            var frame = new Border
            {
                BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(15),
                Margin = new Thickness(0, 0, 0, 7), Background = Brushes.Transparent, Child = target
            };
            if (selected == name) frame.SetResourceReference(Border.BorderBrushProperty, "Accent");
            else frame.BorderBrush = Ui.Line;
            var tile = new Grid { Children = { widget, frame } };
            tile.SetBinding(VisibilityProperty, new System.Windows.Data.Binding("Visibility") { Source = widget });
            Tiles[name] = tile;
            Frames[name] = frame;
            EnableDrag(name, tile, widget, target);
            return tile;
        }

        internal Canvas Overlay { get; set; } = null!;

        private void EnableDrag(string name, Grid tile, FrameworkElement widget, Button button)
        {
            var overlay = Overlay;
            Point start = default;
            Border? ghost = null;
            Border? highlighted = null;
            var scroll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };

            string? Move(Point point)
            {
                if (ghost == null) return null;
                Canvas.SetLeft(ghost, point.X - ghost.Width / 2);
                Canvas.SetTop(ghost, point.Y - ghost.Height / 2);
                var root = (Grid)overlay.Parent;
                var hit = root.InputHitTest(point) as DependencyObject;
                var destination = hit == null ? null : Tiles.FirstOrDefault(pair =>
                    pair.Key != name && pair.Value.IsAncestorOf(hit)).Key;
                var frame = destination == null ? null : Frames[destination];
                if (highlighted != frame)
                {
                    if (highlighted != null)
                    {
                        highlighted.Background = Brushes.Transparent;
                        highlighted.BorderThickness = new Thickness(2);
                        if (selected == null || Frames.GetValueOrDefault(selected) != highlighted) highlighted.BorderBrush = Ui.Line;
                    }
                    highlighted = frame;
                    if (frame != null)
                    {
                        frame.SetResourceReference(Border.BorderBrushProperty, "Accent");
                        frame.Background = Ui.Paint("AccentFill");
                        frame.BorderThickness = new Thickness(3);
                    }
                }
                return destination;
            }

            scroll.Tick += (_, _) =>
            {
                foreach (var viewer in new[] { leftScroll, rightScroll })
                {
                    if (viewer == null || viewer.ScrollableHeight <= 0) continue;
                    var point = Mouse.GetPosition(viewer);
                    if (point.X < 0 || point.X > viewer.ActualWidth || point.Y < 0 || point.Y > viewer.ActualHeight) continue;
                    int delta = point.Y < 26 ? -10 : point.Y > viewer.ActualHeight - 26 ? 10 : 0;
                    if (delta == 0) continue;
                    viewer.ScrollToVerticalOffset(viewer.VerticalOffset + delta);
                    Move(Mouse.GetPosition(overlay));
                }
            };
            // Button owns the capture and keeps its usual click below the drag threshold.
            button.PreviewMouseLeftButtonDown += (_, e) => start = e.GetPosition(overlay);
            button.PreviewMouseMove += (_, e) =>
            {
                if (!button.IsMouseCaptured || e.LeftButton != MouseButtonState.Pressed) return;
                var point = e.GetPosition(overlay);
                if (ghost == null)
                {
                    if (Math.Abs(point.X - start.X) < SystemParameters.MinimumHorizontalDragDistance &&
                        Math.Abs(point.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                    ghost = new Border
                    {
                        Width = tile.ActualWidth * .65, Height = (tile.ActualHeight - 7) * .65,
                        Background = Ui.Paint("PopupFill"), CornerRadius = new CornerRadius(11),
                        BorderThickness = new Thickness(1), BorderBrush = Ui.Line,
                        Child = new Border { Background = new VisualBrush(widget) },
                        Opacity = .88
                    };
                    overlay.Children.Add(ghost);
                    tile.Opacity = .35;
                    button.Cursor = Cursors.SizeAll;
                    scroll.Start();
                }
                Move(point);
            };
            button.Unloaded += (_, _) =>
            {
                scroll.Stop();
                if (button.IsMouseCaptured) button.ReleaseMouseCapture();
            };
            button.LostMouseCapture += (_, _) =>
            {
                if (ghost == null) return;
                scroll.Stop();
                Move(new Point(-1, -1));
                overlay.Children.Remove(ghost);
                ghost = null;
                tile.Opacity = 1;
                button.Cursor = Cursors.Hand;
            };
            button.PreviewMouseLeftButtonUp += (_, e) =>
            {
                if (ghost == null) return;
                e.Handled = true;
                var destination = Move(e.GetPosition(overlay));
                button.ReleaseMouseCapture();
                if (destination == null || owner.tileEditor != this) return;
                selected = name;
                Select(destination);
            };
        }

        private List<string> Column(string name) => Left.Contains(name) ? Left : right;

        private void Select(string name)
        {
            if (selected == null) selected = name;
            else
            {
                var a = Column(selected);
                var b = Column(name);
                int i = a.IndexOf(selected), j = b.IndexOf(name);
                (a[i], b[j]) = (name, selected);
                selected = null;
            }
            owner.Render(false);
        }

        internal FrameworkElement Controls()
        {
            if (selected is not { } name)
                return Ui.Text("Перетащите плитку на другую или нажмите на неё", 13, true);
            var column = Column(name);
            var other = column == Left ? right : Left;
            int index = column.IndexOf(name);
            Button Step(int direction)
            {
                var adjacent = column.Where(n => Tiles.TryGetValue(n, out var tile) && tile.Visibility == Visibility.Visible).ToList();
                int next = adjacent.IndexOf(name) + direction;
                var button = Ui.Button(direction < 0 ? "Поднять" : "Опустить", () =>
                {
                    int j = column.IndexOf(adjacent[next]);
                    (column[index], column[j]) = (column[j], name);
                    Refresh();
                }, direction < 0 ? "\uE70E" : "\uE70D");
                button.IsEnabled = adjacent.Contains(name) && next >= 0 && next < adjacent.Count;
                return button;
            }
            var across = Ui.Button(column == Left ? "Вправо" : "Влево", () =>
            {
                column.RemoveAt(index);
                other.Insert(Math.Min(index, other.Count), name);
                Refresh();
            });
            return Ui.Row(Step(-1), Step(1), across, Ui.Text("Или выберите вторую плитку", 12));
        }

        private void Refresh()
        {
            owner.Render(false);
            if (selected != null && Tiles.TryGetValue(selected, out var tile))
                tile.Dispatcher.BeginInvoke(() => tile.BringIntoView());
        }
    }
}
