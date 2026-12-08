using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;

namespace DupeFinderPro.Controls;

public enum SpriteMode
{
    /// <summary>모든 프레임을 Fps로 반복한다(솥 끓이기, 빈 상태).</summary>
    Loop,
    /// <summary>Progress(0–1)에 맞는 프레임 한 장. ProgressFromFrame부터 ProgressToFrame까지 고르게 나눈다.</summary>
    Progress,
    /// <summary>Frame 한 장을 멈춰 보인다. Frame이 0이면 마지막 프레임.</summary>
    Frame
}

/// <summary>
/// 마녀 스프라이트. 시트는 프레임을 가로로 간격 없이 이어 붙인 PNG다.
/// 프레임 수는 상수로 두지 않고 시트 폭 ÷ 프레임 폭으로 센다(나중에 프레임이 늘어도 그대로 쓴다).
/// 정수 배율로만 키우고 보간을 끈다. Windows "애니메이션 효과"가 꺼져 있으면 반복하지 않고 정지 그림을 보인다.
/// </summary>
public sealed class WitchSprite : Control
{
    public static readonly StyledProperty<string?> SheetProperty =
        AvaloniaProperty.Register<WitchSprite, string?>(nameof(Sheet));
    public static readonly StyledProperty<string?> StillProperty =
        AvaloniaProperty.Register<WitchSprite, string?>(nameof(Still));
    public static readonly StyledProperty<int> FrameWidthProperty =
        AvaloniaProperty.Register<WitchSprite, int>(nameof(FrameWidth));
    public static readonly StyledProperty<int> FrameHeightProperty =
        AvaloniaProperty.Register<WitchSprite, int>(nameof(FrameHeight));
    public static readonly StyledProperty<double> FpsProperty =
        AvaloniaProperty.Register<WitchSprite, double>(nameof(Fps), 8);
    public static readonly StyledProperty<int> ScaleProperty =
        AvaloniaProperty.Register<WitchSprite, int>(nameof(Scale), 3, coerce: (_, v) => Math.Max(1, v));
    public static readonly StyledProperty<SpriteMode> ModeProperty =
        AvaloniaProperty.Register<WitchSprite, SpriteMode>(nameof(Mode));
    public static readonly StyledProperty<double> ProgressProperty =
        AvaloniaProperty.Register<WitchSprite, double>(nameof(Progress));
    public static readonly StyledProperty<int> ProgressFromFrameProperty =
        AvaloniaProperty.Register<WitchSprite, int>(nameof(ProgressFromFrame), 1);
    public static readonly StyledProperty<int> ProgressToFrameProperty =
        AvaloniaProperty.Register<WitchSprite, int>(nameof(ProgressToFrame));
    public static readonly StyledProperty<int> FrameProperty =
        AvaloniaProperty.Register<WitchSprite, int>(nameof(Frame));
    public static readonly StyledProperty<bool> DigitalProperty =
        AvaloniaProperty.Register<WitchSprite, bool>(nameof(Digital));
    public static readonly StyledProperty<int> CellProperty =
        AvaloniaProperty.Register<WitchSprite, int>(nameof(Cell), 2, coerce: (_, v) => Math.Max(1, v));
    public static readonly StyledProperty<int> DotProperty =
        AvaloniaProperty.Register<WitchSprite, int>(nameof(Dot), 2, coerce: (_, v) => Math.Max(1, v));
    public static readonly StyledProperty<int> GapProperty =
        AvaloniaProperty.Register<WitchSprite, int>(nameof(Gap), 1, coerce: (_, v) => Math.Max(0, v));

    /// <summary>시트 경로 (avares://…).</summary>
    public string? Sheet { get => GetValue(SheetProperty); set => SetValue(SheetProperty, value); }
    /// <summary>움직임 줄이기용 정지 그림 경로. 없으면 첫 프레임.</summary>
    public string? Still { get => GetValue(StillProperty); set => SetValue(StillProperty, value); }
    public int FrameWidth { get => GetValue(FrameWidthProperty); set => SetValue(FrameWidthProperty, value); }
    public int FrameHeight { get => GetValue(FrameHeightProperty); set => SetValue(FrameHeightProperty, value); }
    public double Fps { get => GetValue(FpsProperty); set => SetValue(FpsProperty, value); }
    /// <summary>정수 배율 (1·2·3·4).</summary>
    public int Scale { get => GetValue(ScaleProperty); set => SetValue(ScaleProperty, value); }
    public SpriteMode Mode { get => GetValue(ModeProperty); set => SetValue(ModeProperty, value); }
    /// <summary>0–1. Mode=Progress일 때만 쓴다.</summary>
    public double Progress { get => GetValue(ProgressProperty); set => SetValue(ProgressProperty, value); }
    /// <summary>진행률 0일 때의 프레임 (1부터 센다).</summary>
    public int ProgressFromFrame { get => GetValue(ProgressFromFrameProperty); set => SetValue(ProgressFromFrameProperty, value); }
    /// <summary>100% 직전까지 머무는 마지막 프레임 (1부터 센다). 0이면 "마지막 바로 앞" 프레임.</summary>
    public int ProgressToFrame { get => GetValue(ProgressToFrameProperty); set => SetValue(ProgressToFrameProperty, value); }
    /// <summary>Mode=Frame일 때 보일 프레임 (1부터 센다). 0이면 마지막 프레임.</summary>
    public int Frame { get => GetValue(FrameProperty); set => SetValue(FrameProperty, value); }
    /// <summary>
    /// 디지털 마녀: 그림을 형광 점 격자로 찍는다. 프레임을 Cell×Cell 픽셀 칸으로 나눠 밝기 순위를 매기고
    /// (순위 기준이라 어두운 옷도 단계가 고르게 갈린다) 칸마다 Dot px 점 하나를 GlyphRamp1–7 색으로 찍는다.
    /// 빈 칸에는 꺼진 점(GlyphOffBrush)을 찍어 화면 격자가 보이게 한다. 프레임마다 한 번 계산해 비트맵으로 둔다.
    /// </summary>
    public bool Digital { get => GetValue(DigitalProperty); set => SetValue(DigitalProperty, value); }
    /// <summary>점 하나가 덮는 원본 픽셀 수(가로·세로).</summary>
    public int Cell { get => GetValue(CellProperty); set => SetValue(CellProperty, value); }
    /// <summary>점 크기(px).</summary>
    public int Dot { get => GetValue(DotProperty); set => SetValue(DotProperty, value); }
    /// <summary>점 사이 간격(px).</summary>
    public int Gap { get => GetValue(GapProperty); set => SetValue(GapProperty, value); }

    private static readonly Dictionary<(string, int, int, int, int), Bitmap?> DotCache = [];

    private static readonly Dictionary<string, Bitmap?> Cache = [];

    private readonly DispatcherTimer _timer = new();
    private int _tick;

    static WitchSprite()
    {
        AffectsMeasure<WitchSprite>(FrameWidthProperty, FrameHeightProperty, ScaleProperty,
            DigitalProperty, CellProperty, DotProperty, GapProperty);
        AffectsRender<WitchSprite>(SheetProperty, StillProperty, ModeProperty, ProgressProperty,
            ProgressFromFrameProperty, ProgressToFrameProperty, FrameProperty);
    }

    public WitchSprite()
    {
        _timer.Tick += (_, _) => { _tick++; InvalidateVisual(); };
    }

    /// <summary>시트의 프레임 수 (시트 폭 ÷ 프레임 폭).</summary>
    public int FrameCount => Load(Sheet) is { } sheet && FrameWidth > 0 ? Math.Max(1, sheet.PixelSize.Width / FrameWidth) : 1;

    /// <summary>진행률에 맞는 프레임 번호(1부터). HANDOFF 6장: 프레임 = from + floor(진행률 × 칸 수), to에서 멈춘다.</summary>
    public static int FrameForProgress(double progress, int from, int to)
    {
        if (to < from) to = from;
        var span = to - from + 1;
        var p = double.IsNaN(progress) ? 0 : Math.Clamp(progress, 0, 1);
        return Math.Min(to, from + (int)Math.Floor(p * span));
    }

    private int Cols => FrameWidth / Cell;
    private int Rows => FrameHeight / Cell;
    private int Pitch => Dot + Gap;

    protected override Size MeasureOverride(Size availableSize) =>
        Digital ? new(Cols * Pitch, Rows * Pitch)
                : new(FrameWidth * Scale, FrameHeight * Scale);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        UpdateTimer();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _timer.Stop();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ModeProperty || change.Property == FpsProperty || change.Property == IsVisibleProperty)
            UpdateTimer();
    }

    private void UpdateTimer()
    {
        var animate = Mode == SpriteMode.Loop && IsVisible && Fps > 0 && VisualRoot is not null && !MotionSettings.ReduceMotion;
        if (!animate)
        {
            _timer.Stop();
            return;
        }
        _timer.Interval = TimeSpan.FromSeconds(1 / Fps);
        _timer.Start();
    }

    public override void Render(DrawingContext context)
    {
        if (FrameWidth <= 0 || FrameHeight <= 0)
            return;

        var dest = new Rect(0, 0, FrameWidth * Scale, FrameHeight * Scale);
        using var _ = context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None });

        // 움직임 줄이기: 반복 그림은 정지 그림으로 바꾼다. 진행·완료 프레임은 한 장이라 그대로 둔다.
        if (!Digital && Mode == SpriteMode.Loop && MotionSettings.ReduceMotion && Load(Still) is { } still)
        {
            context.DrawImage(still, new Rect(0, 0, still.PixelSize.Width, still.PixelSize.Height), dest);
            return;
        }

        if (Load(Sheet) is not { } sheet)
            return;

        var count = Math.Max(1, sheet.PixelSize.Width / FrameWidth);
        var frame = Mode switch
        {
            SpriteMode.Loop => MotionSettings.ReduceMotion ? 1 : _tick % count + 1,
            SpriteMode.Progress => FrameForProgress(Progress, ProgressFromFrame, ProgressToFrame > 0 ? ProgressToFrame : count - 1),
            _ => Frame > 0 ? Frame : count
        };
        frame = Math.Clamp(frame, 1, count);

        if (Digital)
        {
            if (DotFrame(sheet, frame) is { } dots)
                context.DrawImage(dots, new Rect(0, 0, dots.PixelSize.Width, dots.PixelSize.Height),
                    new Rect(0, 0, Cols * Pitch, Rows * Pitch));
            return;
        }

        var source = new Rect((frame - 1) * FrameWidth, 0, FrameWidth, FrameHeight);
        context.DrawImage(sheet, source, dest);
    }

    // ── 디지털 마녀 ─────────────────────────────────────────────────────

    private Bitmap? DotFrame(Bitmap sheet, int frame)
    {
        var key = (Sheet ?? string.Empty, frame, Cell, Dot, Gap);
        if (DotCache.TryGetValue(key, out var cached))
            return cached;

        Bitmap? result = null;
        var w = sheet.PixelSize.Width;
        var h = sheet.PixelSize.Height;
        var stride = w * 4;
        var src = new byte[stride * h];
        var handle = System.Runtime.InteropServices.GCHandle.Alloc(src, System.Runtime.InteropServices.GCHandleType.Pinned);
        try
        {
            sheet.CopyPixels(new PixelRect(0, 0, w, h), handle.AddrOfPinnedObject(), src.Length, stride);
            var bgra = sheet.Format is not { } fmt || fmt == PixelFormat.Bgra8888;

            var cols = Cols; var rows = Rows; var cell = Cell;
            var lum = new double[rows, cols];
            var on = new bool[rows, cols];
            var lit = new List<double>();
            var x0 = (frame - 1) * FrameWidth;
            for (var r = 0; r < rows; r++)
            for (var c = 0; c < cols; c++)
            {
                double sumL = 0, sumA = 0; var n = 0;
                for (var py = r * cell; py < (r + 1) * cell && py < h; py++)
                for (var px = x0 + c * cell; px < x0 + (c + 1) * cell && px < w; px++)
                {
                    var o = py * stride + px * 4;
                    double R = bgra ? src[o + 2] : src[o], G = src[o + 1], B = bgra ? src[o] : src[o + 2], A = src[o + 3] / 255.0;
                    n++;
                    if (A <= 0) continue;
                    // 알파가 미리 곱해져 있을 수 있으므로 알파로 나눠 원래 밝기를 잰다
                    sumL += Math.Min(1, (0.2126 * R + 0.7152 * G + 0.0722 * B) / 255.0 / Math.Max(A, 1e-3)) * A;
                    sumA += A;
                }
                if (n > 0 && sumA / n >= 0.4)
                {
                    on[r, c] = true;
                    lum[r, c] = sumL / sumA;
                    lit.Add(lum[r, c]);
                }
            }

            // 순위로 7단계를 나눈다(히스토그램 평활화). 어두운 마녀 옷도 윤곽이 갈린다.
            lit.Sort();
            int Level(double v)
            {
                var i = lit.BinarySearch(v);
                if (i < 0) i = ~i;
                var rank = lit.Count > 1 ? (double)i / (lit.Count - 1) : 1;
                return 1 + Math.Min(6, (int)(rank * 7));
            }

            var colors = new Color[8];
            for (var k = 0; k < 8; k++)
                colors[k] = this.TryFindResource($"GlyphRamp{k}Brush", out var b) && b is ISolidColorBrush sb ? sb.Color : Colors.LimeGreen;
            var off = this.TryFindResource("GlyphOffBrush", out var ob) && ob is ISolidColorBrush osb ? osb.Color : Color.FromRgb(13, 24, 15);

            var pitch = Pitch;
            var ow = cols * pitch; var oh = rows * pitch;
            var dst = new byte[ow * oh * 4];
            for (var r = 0; r < rows; r++)
            for (var c = 0; c < cols; c++)
            {
                var col = on[r, c] ? colors[Level(lum[r, c])] : off;
                for (var dy = 0; dy < Dot; dy++)
                for (var dx = 0; dx < Dot; dx++)
                {
                    var o = ((r * pitch + dy) * ow + c * pitch + dx) * 4;
                    dst[o] = col.B; dst[o + 1] = col.G; dst[o + 2] = col.R; dst[o + 3] = 255;
                }
            }

            var wb = new WriteableBitmap(new PixelSize(ow, oh), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            using (var fb = wb.Lock())
            {
                for (var y = 0; y < oh; y++)
                    System.Runtime.InteropServices.Marshal.Copy(dst, y * ow * 4, fb.Address + y * fb.RowBytes, ow * 4);
            }
            result = wb;
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or ArgumentException)
        {
            result = null;
        }
        finally
        {
            handle.Free();
        }
        DotCache[key] = result;
        return result;
    }

    private static Bitmap? Load(string? uri)
    {
        if (string.IsNullOrEmpty(uri))
            return null;
        if (Cache.TryGetValue(uri, out var cached))
            return cached;
        Bitmap? bitmap = null;
        try
        {
            using var stream = AssetLoader.Open(new Uri(uri));
            bitmap = new Bitmap(stream);
        }
        catch (Exception ex) when (ex is FileNotFoundException or UriFormatException or InvalidOperationException)
        {
            // 그림이 없으면 아무것도 그리지 않는다. 글자 줄이 같은 내용을 보인다.
        }
        Cache[uri] = bitmap;
        return bitmap;
    }
}
