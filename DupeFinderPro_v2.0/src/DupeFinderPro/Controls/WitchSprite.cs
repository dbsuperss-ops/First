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

    private static readonly Dictionary<string, Bitmap?> Cache = [];

    private readonly DispatcherTimer _timer = new();
    private int _tick;

    static WitchSprite()
    {
        AffectsMeasure<WitchSprite>(FrameWidthProperty, FrameHeightProperty, ScaleProperty);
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

    protected override Size MeasureOverride(Size availableSize) =>
        new(FrameWidth * Scale, FrameHeight * Scale);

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
        if (Mode == SpriteMode.Loop && MotionSettings.ReduceMotion && Load(Still) is { } still)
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

        var source = new Rect((frame - 1) * FrameWidth, 0, FrameWidth, FrameHeight);
        context.DrawImage(sheet, source, dest);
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
