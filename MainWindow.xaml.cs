using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace TrainArrivalChart;

public partial class MainWindow : Window
{
    private readonly Rail12306Service _rail = new();
    private ChartDataSnapshot? _snapshot;
    private CancellationTokenSource? _cts;
    private DrawingVisual? _currentVisual;
    private double _visualHeight = 300;
    private double _zoom = 1.0;
    private readonly DispatcherTimer _filterDebounce;

    private Point _panStart;
    private double _panH, _panV;
    private bool _isPanning;

    public MainWindow()
    {
        InitializeComponent();
        DatePicker.SelectedDate = DateTime.Today;

        _filterDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _filterDebounce.Tick += (_, _) => { _filterDebounce.Stop(); RenderPreview(); };

        RefreshCacheCombo();

        Loaded += async (_, _) =>
        {
            double workW = SystemParameters.WorkArea.Width - 32;
            double workH = SystemParameters.WorkArea.Height - 32;
            Width = Math.Min(Width, workW);
            Height = Math.Min(Height, workH);
            Left = (SystemParameters.WorkArea.Width - Width) / 2;
            Top = (SystemParameters.WorkArea.Height - Height) / 2;
            FitWidth();
            await FetchDataAsync();
        };
    }

    private void RefreshCacheCombo()
    {
        CacheCombo.Items.Clear();
        foreach (var file in Rail12306Service.GetCacheFiles())
        {
            var snap = Rail12306Service.LoadCache(file);
            if (snap == null) continue;
            CacheCombo.Items.Add(new ComboBoxItem
            {
                Content = $"{snap.StationOfficialName}站  {snap.Date}（{snap.Trains.Count} 趟）",
                Tag = file
            });
        }
        if (CacheCombo.Items.Count > 0 && CacheCombo.SelectedIndex < 0) CacheCombo.SelectedIndex = 0;
    }

    private async void FetchButton_Click(object sender, RoutedEventArgs e)
    {
        await FetchDataAsync();
    }

    private async Task FetchDataAsync()
    {
        string station = StationInput.Text.Trim();
        if (string.IsNullOrEmpty(station))
        {
            MessageBox.Show("请输入车站名称。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        DateTime date = DatePicker.SelectedDate ?? DateTime.Today;

        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        FetchButton.IsEnabled = false;
        FetchButton.Content = "正在从 12306 拉取数据，请稍候…";

        var progress = new Progress<FetchProgress>(p =>
        {
            if (p.Total > 0)
            {
                FetchProgressBar.IsIndeterminate = false;
                FetchProgressBar.Maximum = p.Total;
                FetchProgressBar.Value = p.Done;
            }
            else
            {
                FetchProgressBar.IsIndeterminate = true;
            }
            StatusText.Text = p.Message;
        });

        try
        {
            var snap = await _rail.FetchAsync(station, date, progress, token);
            _snapshot = snap;
            StationInput.Text = snap.StationOfficialName;
            FetchProgressBar.IsIndeterminate = false;
            FetchProgressBar.Value = FetchProgressBar.Maximum;

            int realChecks = snap.Trains.Count(t => t.TicketChecks.Count > 0);
            int late = snap.Trains.Count(t => t.DelayKnown && t.DelayMinutes > 0);
            StatusText.Text = $"成功！{snap.StationOfficialName}站 {snap.Date} 共 {snap.Trains.Count} 趟车；{realChecks} 趟有真实检票口，{late} 趟晚点。已缓存至本地。";
            RefreshCacheCombo();
            RenderPreview();
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "已取消本次拉取。";
            FetchProgressBar.IsIndeterminate = false;
        }
        catch (Exception ex)
        {
            FetchProgressBar.IsIndeterminate = false;
            StatusText.Text = "拉取失败：" + ex.Message;
            // 若有本地缓存则自动兜底
            var caches = Rail12306Service.GetCacheFiles();
            if (caches.Count > 0 && _snapshot == null)
            {
                var fallback = Rail12306Service.LoadCache(caches[0]);
                if (fallback != null)
                {
                    _snapshot = fallback;
                    StatusText.Text += $"\n已自动回退加载本地缓存（{fallback.StationOfficialName}站 {fallback.Date}）。";
                    RenderPreview();
                }
            }
            MessageBox.Show($"从 12306 拉取数据时遇到问题：\n{ex.Message}\n\n如果是网络波动，请稍后再点「从 12306 拉取最新数据」。", "获取数据提示", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            FetchButton.IsEnabled = true;
            FetchButton.Content = "从 12306 拉取最新数据";
        }
    }

    private void QuickStation_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is string s)
        {
            StationInput.Text = s;
        }
    }

    private void CacheButton_Click(object sender, RoutedEventArgs e)
    {
        string? file = null;
        if (CacheCombo.SelectedItem is ComboBoxItem item) file = item.Tag as string;
        if (string.IsNullOrEmpty(file))
        {
            var list = Rail12306Service.GetCacheFiles();
            if (list.Count > 0) file = list[0];
        }
        if (string.IsNullOrEmpty(file))
        {
            MessageBox.Show("暂无本地缓存，请先点击「从 12306 拉取最新数据」。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var snap = Rail12306Service.LoadCache(file);
        if (snap != null)
        {
            _cts?.Cancel();
            _snapshot = snap;
            StationInput.Text = snap.StationOfficialName;
            if (DateTime.TryParse(snap.Date, out var dt)) DatePicker.SelectedDate = dt;
            StatusText.Text = $"已从本地缓存加载 {snap.StationOfficialName}站 {snap.Date} 数据（原始获取时间：{snap.GeneratedAt}）。";
            RenderPreview();
        }
    }

    private void PresetTime_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is string pair)
        {
            var parts = pair.Split(',');
            StartTimeInput.Text = parts[0];
            EndTimeInput.Text = parts[1];
            ApplyFilterNow();
        }
    }

    private void Next3Hours_Click(object sender, RoutedEventArgs e)
    {
        var now = DateTime.Now;
        int s = now.Hour * 60 + now.Minute;
        StartTimeInput.Text = ChartRenderer.FmtMinutes(s);
        EndTimeInput.Text = ChartRenderer.FmtMinutes(s + 180);
        ApplyFilterNow();
    }

    private void ApplyTime_Click(object sender, RoutedEventArgs e) => ApplyFilterNow();

    private void TimeInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) ApplyFilterNow();
    }

    private void Filter_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        _filterDebounce.Stop();
        _filterDebounce.Start();
    }

    private FilterParams CollectFilter(bool showError = false)
    {
        int s = ChartRenderer.ToMinutes(StartTimeInput.Text.Trim());
        int e = ChartRenderer.ToMinutes(EndTimeInput.Text.Trim());
        if (s < 0 || e < 0)
        {
            if (showError) MessageBox.Show("时间格式不正确，请使用 HH:mm 格式（如 06:30 或 18:00）。", "格式提示", MessageBoxButton.OK, MessageBoxImage.Information);
            s = 0; e = 1439;
        }
        string type = "all";
        if (TypeFilterCombo.SelectedItem is ComboBoxItem ci && ci.Tag is string t) type = t;
        return new FilterParams
        {
            StartMin = s,
            EndMin = e,
            TypeFilter = type,
            OnlyLate = OnlyLateCheck.IsChecked == true,
            OnlyWithCheck = OnlyWithCheckBox.IsChecked == true,
            Keyword = SearchInput.Text ?? ""
        };
    }

    private void ApplyFilterNow()
    {
        CollectFilter(true);
        RenderPreview();
    }

    private void RenderPreview()
    {
        var fp = CollectFilter(false);
        string station = _snapshot?.StationOfficialName ?? StationInput.Text.Trim();
        string date = _snapshot?.Date ?? (DatePicker.SelectedDate?.ToString("yyyy-MM-dd") ?? DateTime.Today.ToString("yyyy-MM-dd"));
        string genAt = _snapshot?.GeneratedAt ?? "尚未获取";

        List<TrainItem> list = _snapshot != null
            ? ChartRenderer.Filter(_snapshot, fp)
            : new List<TrainItem>();

        _visualHeight = Math.Max(300, ChartRenderer.TopPad + Math.Max(1, list.Count) * 42 + ChartRenderer.BottomPad);
        _currentVisual = ChartRenderer.CreateVisual(list, station, date, genAt, fp, _zoom);

        ChartImage.Source = ChartRenderer.RenderToBitmap(_currentVisual, ChartRenderer.CanvasWidth, _visualHeight, _zoom);
        ChartImage.Width = ChartRenderer.CanvasWidth * _zoom;
        ChartImage.Height = _visualHeight * _zoom;
        ZoomLabel.Text = $"{(int)Math.Round(_zoom * 100)}%";

        int lateCount = list.Count(t => t.DelayKnown && t.DelayMinutes > 0);
        string endLbl = fp.EndMin >= 1440 ? ChartRenderer.FmtMinutes(fp.EndMin) + "(次日)" : (fp.EndMin == 1439 ? "24:00" : ChartRenderer.FmtMinutes(fp.EndMin));
        StatTextBlock.Text = $"{station}站  {date}  {ChartRenderer.FmtMinutes(fp.StartMin)} – {endLbl}   |   显示 {list.Count} 趟（晚点 {lateCount} 趟）";
    }

    private void UpdatePreviewSize()
    {
        FitWidth();
    }

    private void FitWidth()
    {
        double avail = PreviewScroller.ActualWidth - 44;
        if (avail < 400) avail = 1000;
        _zoom = Math.Max(0.4, Math.Min(3.0, avail / ChartRenderer.CanvasWidth));
        RenderPreview();
    }

    private void FitWidth_Click(object sender, RoutedEventArgs e) => FitWidth();

    private void ZoomIn_Click(object sender, RoutedEventArgs e)
    {
        _zoom = Math.Min(3.0, _zoom + 0.15);
        RenderPreview();
    }

    private void ZoomOut_Click(object sender, RoutedEventArgs e)
    {
        _zoom = Math.Max(0.4, _zoom - 0.15);
        RenderPreview();
    }

    private void PreviewScroller_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            e.Handled = true;
            double factor = e.Delta > 0 ? 1.1 : 1 / 1.1;
            _zoom = Math.Max(0.4, Math.Min(3.0, _zoom * factor));
            RenderPreview();
        }
    }

    private void PreviewScroller_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _isPanning = true;
        _panStart = e.GetPosition(PreviewScroller);
        _panH = PreviewScroller.HorizontalOffset;
        _panV = PreviewScroller.VerticalOffset;
        PreviewScroller.CaptureMouse();
        Cursor = Cursors.ScrollAll;
        e.Handled = true;
    }

    private void PreviewScroller_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _isPanning = false;
        PreviewScroller.ReleaseMouseCapture();
        Cursor = Cursors.Arrow;
    }

    private void PreviewScroller_MouseMove(object sender, MouseEventArgs e)
    {
        if (_isPanning && e.LeftButton == MouseButtonState.Pressed)
        {
            Point cur = e.GetPosition(PreviewScroller);
            double dx = cur.X - _panStart.X;
            double dy = cur.Y - _panStart.Y;
            PreviewScroller.ScrollToHorizontalOffset(_panH - dx);
            PreviewScroller.ScrollToVerticalOffset(_panV - dy);
        }
        else if (_isPanning)
        {
            _isPanning = false;
            Cursor = Cursors.Arrow;
        }
    }

    private BitmapSource BuildHighResBitmap(double scale = 2.0)
    {
        if (_currentVisual == null) throw new InvalidOperationException("画布尚未初始化。");
        return ChartRenderer.RenderToBitmap(_currentVisual, ChartRenderer.CanvasWidth, _visualHeight, scale);
    }

    private string SuggestFileName(string ext)
    {
        string station = _snapshot?.StationOfficialName ?? "车站";
        string date = _snapshot?.Date ?? DateTime.Today.ToString("yyyyMMdd");
        string s = ChartRenderer.FmtMinutes(CollectFilter().StartMin).Replace(":", "");
        string e = ChartRenderer.FmtMinutes(CollectFilter().EndMin).Replace(":", "");
        return $"{station}站_列车到站时间图_{date}_{s}-{e}.{ext}";
    }

    private void ExportPng_Click(object sender, RoutedEventArgs e)
    {
        if (_currentVisual == null)
        {
            MessageBox.Show("请先拉取数据生成图表。", "提示");
            return;
        }
        var dlg = new SaveFileDialog
        {
            Title = "导出超高清 PNG 图片",
            Filter = "PNG 图片 (*.png)|*.png",
            FileName = SuggestFileName("png")
        };
        if (dlg.ShowDialog(this) != true) return;

        try
        {
            var bmp = BuildHighResBitmap(2.0);
            ChartRenderer.SavePng(bmp, dlg.FileName);
            StatusText.Text = $"已导出超清 PNG：{dlg.FileName}（{bmp.PixelWidth} × {bmp.PixelHeight} 像素）";
            MessageBox.Show($"图片已成功保存！\n尺寸：{bmp.PixelWidth} × {bmp.PixelHeight}\n路径：{dlg.FileName}", "导出成功", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show("导出图片失败：" + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void CopyImage_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var bmp = BuildHighResBitmap(2.0);
            Clipboard.SetImage(bmp);
            StatusText.Text = "已复制 2x 超清图片到剪贴板，可在微信/QQ/Word 中直接 Ctrl+V 粘贴。";
            MessageBox.Show("超清图片已复制到剪贴板！\n现在可以在微信、QQ、Word 或画图中直接按 Ctrl+V 粘贴。", "复制成功", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show("复制图片失败：" + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ExportCsv_Click(object sender, RoutedEventArgs e)
    {
        if (_snapshot == null)
        {
            MessageBox.Show("请先拉取数据。", "提示");
            return;
        }
        var dlg = new SaveFileDialog
        {
            Title = "导出车次数据 CSV",
            Filter = "CSV 表格 (*.csv)|*.csv",
            FileName = SuggestFileName("csv")
        };
        if (dlg.ShowDialog(this) != true) return;

        try
        {
            var list = ChartRenderer.Filter(_snapshot, CollectFilter());
            var sb = new StringBuilder();
            sb.AppendLine("车次,类型,始发站,终到站,到达时间,发车时间,正晚点,候车室,检票口");
            foreach (var t in list)
            {
                string delay = t.DelayKnown ? (t.DelayMinutes > 0 ? $"晚点{t.DelayMinutes}分" : (t.DelayMinutes < 0 ? $"早点{-t.DelayMinutes}分" : "正点")) : "未知";
                string Row(params string[] cells) => string.Join(",", cells.Select(c => $"\"{(c ?? "").Replace("\"", "\"\"")}\""));
                sb.AppendLine(Row(t.Number, ChartRenderer.TypeOf(t.Number), t.Origin, t.Terminal, t.Arrival ?? "", t.Departure ?? "", delay, t.WaitingRoom ?? "", string.Join(" ", t.TicketChecks)));
            }
            File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true));
            StatusText.Text = $"已导出 CSV（{list.Count} 条记录）：{dlg.FileName}";
        }
        catch (Exception ex)
        {
            MessageBox.Show("导出 CSV 失败：" + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
