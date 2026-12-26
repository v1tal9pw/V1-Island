using System.Windows.Media.Animation;
using Microsoft.Win32;

namespace V1Island;

internal sealed partial class IslandWindow
{
    private static readonly System.Media.SoundPlayer KeyClick = CreateClick();
    private static System.Media.SoundPlayer CreateClick()
    {
        var wav = new MemoryStream();
        using var w = new BinaryWriter(wav,System.Text.Encoding.ASCII,true);
        w.Write("RIFF"u8); w.Write(1236); w.Write("WAVEfmt "u8); w.Write(16);
        w.Write((short)1); w.Write((short)1); w.Write(24000); w.Write(48000);
        w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(1200);
        var noise = new Random(17);
        for (int i=0;i<600;i++)
            w.Write((short)(Math.Exp(-i/95d) * (noise.Next(-4200,4200)+2300*Math.Sin(i*.48))));
        wav.Position = 0;
        return new System.Media.SoundPlayer(wav);
    }

    private Action? flushDraft;
    private FrameworkElement WriterView()
    {
        var documents = pendingDocuments ?? store.Read<List<string>>("writer-docs") ?? [];
        if (documents.Count == 0) documents.Add("");
        int index = Math.Clamp(store.Read<int>("writer-index"),0,documents.Count-1);
        bool paper = store.Read<bool?>("writer-paper") ?? prefs.WhiteTheme;
        bool light = !store.Read<bool>("writer-dark");
        bool sound = store.Read<bool>("writer-click");
        var editor = new TextBox
        {
            Text = documents[index], AcceptsReturn = true, AcceptsTab = true, TextWrapping = TextWrapping.Wrap,
            FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 17, Background = Brushes.Transparent,
            BorderBrush = Brushes.Transparent, VerticalContentAlignment = VerticalAlignment.Bottom,
            Padding = new Thickness(23,16,23,37), VerticalScrollBarVisibility = ScrollBarVisibility.Hidden
        };
        System.Windows.Automation.AutomationProperties.SetName(editor,"Текст документа");
        var count = Ui.Text("",12,quiet:true);
        editor.Resources["AccentInk"] = Brushes.Transparent;
        var stage = new Grid { ClipToBounds = true };
        var surface = new Border { CornerRadius = new CornerRadius(18) };
        stage.Children.Add(surface);
        var shift = new TranslateTransform();
        var mechanism = new Canvas { IsHitTestVisible = false, RenderTransform = shift };
        var beam = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 116,220 L 0,0 L 244,0 L 128,220 Z"),
            Fill = new LinearGradientBrush(Color.FromArgb(85,255,231,184),Color.FromArgb(0,255,231,184),new Point(.5,1),new Point(.5,.08)),
            Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 30 }
        };
        Canvas.SetTop(beam,-220);
        Canvas.SetLeft(beam,-122);
        mechanism.Children.Add(beam);
        var body = new Border { Width = 44, Height = 14, CornerRadius = new CornerRadius(7),
            Background = new LinearGradientBrush(Color.FromRgb(164,166,177),Color.FromRgb(51,53,62),90),
            Child = Ui.Row(Ui.Icon("\uE70E",10,Brushes.White)).WithMargin(new Thickness(16,0,0,0)) };
        Canvas.SetLeft(body,-22);
        Canvas.SetTop(body,-7);
        mechanism.Children.Add(body);
        var lamp = new Border { Width = 5, Height = 5, CornerRadius = new CornerRadius(3), Background = Brushes.Wheat };
        Canvas.SetLeft(lamp,-13);
        Canvas.SetTop(lamp,-2);
        mechanism.Children.Add(lamp);
        stage.Children.Add(new Border { Background = Ui.Solid(105,136,137,148), Height = 1,
            VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(14,0,14,21) });
        stage.Children.Add(mechanism);
        stage.Children.Add(editor);
        void Paint()
        {
            editor.SelectionBrush = paper ? Brushes.Black : Brushes.White;
            surface.Background = paper ? Ui.Solid(255,244,244,246) : Ui.Solid(255,19,19,22);
            editor.Foreground = editor.CaretBrush = paper ? Brushes.Black : Brushes.White;
            lamp.Visibility = beam.Visibility = light ? Visibility.Visible : Visibility.Hidden;
        }
        Paint();
        void Position()
        {
            if (!editor.IsLoaded || stage.ActualWidth < 50) return;
            Rect caret = editor.GetRectFromCharacterIndex(editor.CaretIndex);
            if (caret.IsEmpty) return;
            shift.Y = stage.ActualHeight - 21;
            double x = Math.Clamp(caret.X,23,stage.ActualWidth-23);
            if (Math.Abs(shift.X-x)<.1) return;
            double start = shift.X;
            shift.X = x;
            shift.BeginAnimation(TranslateTransform.XProperty, MotionScale == 0 || start == 0 ? null :
                new DoubleAnimation(start,x,TimeSpan.FromMilliseconds((start-x>65 ? 180 : 90)*MotionScale))
                { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
        }
        var pending = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        void Save()
        {
            pending.Stop();
            if (documents[index] == editor.Text) return;
            documents[index] = editor.Text;
            SaveDocuments(documents);
        }
        flushDraft = Save;
        pending.Tick += (_,_) => Save();
        void Select(int next)
        {
            Save();
            if (pendingDocuments != null) return;
            if (next == documents.Count)
            {
                if (!TryWrite(() => store.Write("writer-docs", documents.Append("").ToList()))) return;
                documents.Add("");
            }
            if (!TryWrite(() => store.Write("writer-index",next))) return;
            Open(Page.Writer);
        }
        editor.Loaded += (_,_) => { editor.Focus(); editor.CaretIndex = editor.Text.Length; editor.ScrollToEnd(); Position(); };
        editor.SelectionChanged += (_,_) => Dispatcher.InvokeAsync(Position,DispatcherPriority.Loaded);
        editor.SizeChanged += (_,_) => Position();
        editor.TextChanged += (_,_) =>
        {
            count.Text = $"{editor.Text.Length} зн.";
            pending.Stop();
            pending.Start();
        };
        count.Text = $"{editor.Text.Length} зн.";
        editor.PreviewTextInput += (_,_) => { if (sound) KeyClick.Play(); };
        void Export()
        {
            choosingFavorite = true;
            try
            {
                var dlg = new SaveFileDialog { Filter = "Текст|*.txt|Markdown|*.md",FileName = $"Документ {index+1}" };
                if (dlg.ShowDialog(this) == true) File.WriteAllText(dlg.FileName,editor.Text);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Feedback("Не удалось записать файл"); }
            finally { choosingFavorite = false; }
        }
        var menu = Ui.Menu($"Документ {index+1}",documents.Select((text,i) => ($"{i+1}   {text.Split('\n')[0].Trim()[..Math.Min(26,text.Split('\n')[0].Trim().Length)]}",(Action)(() => Select(i)))));
        ((MenuItem)menu.ContextMenu!.Items[index]).IsChecked = true;
        var controls = Ui.Row(menu,Ui.Button("Новый документ",()=>Select(documents.Count),"\uE710"),
            Ui.Button("Бумага",()=> { paper = !paper; TryWrite(() => store.Write("writer-paper",paper)); Paint(); },"\uE790"));
        var clicks = Ui.Button("Звук клавиш",()=>{},Glyph.Volume);
        clicks.Click += (_,_) => { sound = !sound; clicks.Opacity = sound ? 1 : .55; TryWrite(() => store.Write("writer-click",sound)); };
        clicks.Opacity = sound ? 1 : .55;
        var tools = Ui.Row(count,clicks,Ui.Button("Свет",()=> { light = !light; TryWrite(() => store.Write("writer-dark",!light)); Paint(); },"\uE706"),
            Ui.Button("Экспорт",Export,Glyph.Download));
        var bar = Ui.Split(controls,tools).WithMargin(new Thickness(0,0,0,10));
        DockPanel.SetDock(bar,Dock.Top);
        return new DockPanel { Children = { bar,stage } };
    }
}
