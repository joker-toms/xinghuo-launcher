using System.Diagnostics;
using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GNN.Core;
using Ellipse = System.Windows.Shapes.Ellipse;

namespace GNN.App;

/// <summary>
/// 启动动画：我的世界风格的铁镐与铁锄从两侧抡进来敲在一起，打出火星（伴随打铁声与火星落地声），
/// 火星汇聚、两把工具相交定型成徽章图标，最后浮现「星星之火，可以燎原」。
/// 自定义动画支持图片与视频：图片当作定型徽章用，视频则整窗播放。
/// 只在正常启动路径出现，自检与关闭动画时都会被跳过；点击窗口任意位置可立即结束。
/// </summary>
public partial class SplashWindow : Window
{
    private const double FadeInMs = 240;
    private const double InStartMs = 120;
    private const double ClashMs = 760;
    private const double LandMs = 1180;
    private const double GatherStartMs = 1280;
    private const double GatherEndMs = 2180;
    private const double EmblemStartMs = 2180;
    private const double TitleStartMs = 2500;
    private const double TitleMs = 520;
    private const double HoldUntilMs = 3420;
    private const double FadeOutMs = 320;
    private const double VideoMaxMs = 15000;
    private const double VideoOpenTimeoutMs = 2600;

    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".m4v", ".wmv", ".avi", ".mov", ".mkv", ".webm",
    };

    private readonly LauncherConfig _config;
    private readonly string? _videoPath;
    private readonly ImageSource? _customEmblem;
    private readonly List<Spark> _sparks = new();
    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = new();
    private readonly SoundPlayer? _clangSound;
    private readonly SoundPlayer? _sparkSound;
    private bool _clangPlayed;
    private bool _landPlayed;
    private bool _videoOpened;
    private bool _fallback;
    private bool _closing;

    public SplashWindow(LauncherConfig config)
    {
        _config = config;

        var custom = config.SplashCustomImage;
        var usable = !string.IsNullOrWhiteSpace(custom) && File.Exists(custom);
        if (usable && VideoExtensions.Contains(Path.GetExtension(custom)))
        {
            _videoPath = custom;
        }
        else if (usable)
        {
            _customEmblem = TryLoadImage(custom);
        }

        InitializeComponent();

        if (_videoPath is not null)
        {
            // 视频走 MediaElement，分层透明窗口里视频常常只出黑屏，这里改成普通不透明窗口。
            // XAML 里写的是透明窗，必须在句柄创建前覆盖回来。
            AllowsTransparency = false;
            Background = Brushes.Black;
        }

        _clangSound = LoadSound("splash-clang.wav");
        _sparkSound = LoadSound("splash-spark.wav");

        Loaded += OnLoaded;
        MouseDown += (_, _) => BeginClose();

        _timer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(16),
        };
        _timer.Tick += OnTick;
    }

    /// <summary>选的是视频就当整段自定义动画播，不再走内置打铁动画。</summary>
    public bool IsVideoMode => _videoPath is not null;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (IsVideoMode)
        {
            StartVideo();
            return;
        }

        StartBuiltin();
    }

    private void StartVideo()
    {
        RootGrid.Opacity = 1;
        StageBorder.Visibility = Visibility.Collapsed;
        VideoHost.Visibility = Visibility.Visible;
        VideoPlayer.MediaEnded += (_, _) => BeginClose();
        VideoPlayer.MediaFailed += (_, _) => BeginClose();
        VideoPlayer.MediaOpened += (_, _) =>
        {
            _videoOpened = true;
        };
        VideoPlayer.Source = new Uri(_videoPath!, UriKind.Absolute);
        VideoPlayer.Play();
        _clock.Restart();
        _timer.Start();
    }

    private void StartBuiltin()
    {
        PickImage.Source = LoadPackImage("assets/spark-pickaxe.png");
        HoeImage.Source = LoadPackImage("assets/spark-hoe.png");
        Emblem.Source = _customEmblem ?? LoadPackImage("assets/spark-icon.png");
        LayoutTools();
        BuildGatherSparks();
        _clock.Restart();
        _timer.Start();
    }

    /// <summary>
    /// 视频开不起来（缺解码器、Media Foundation 被裁掉、文件坏）时不留黑屏，
    /// 直接退回内置打铁动画。窗口此时已不可透明，所以只把舞台重新显示出来。
    /// </summary>
    private void StartBuiltinFallback()
    {
        _fallback = true;
        try
        {
            VideoPlayer.Stop();
            VideoPlayer.Source = null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
        }

        VideoHost.Visibility = Visibility.Collapsed;
        StageBorder.Visibility = Visibility.Visible;
        RootGrid.Opacity = 0;
        _clangPlayed = false;
        _landPlayed = false;
        StartBuiltin();
    }

    private void LayoutTools()
    {
        var width = Math.Max(1, ActualWidth);
        var height = Math.Max(1, ActualHeight);
        var size = PickImage.Width;
        CenterX = width / 2;
        CenterY = height / 2 - 58;
        Canvas.SetLeft(PickImage, CenterX - size / 2);
        Canvas.SetTop(PickImage, CenterY - size / 2);
        Canvas.SetLeft(HoeImage, CenterX - size / 2);
        Canvas.SetTop(HoeImage, CenterY - size / 2);
    }

    private double CenterX { get; set; } = 320;

    private double CenterY { get; set; } = 142;

    private void BuildGatherSparks()
    {
        SparkLayer.Children.Clear();
        _sparks.Clear();

        var random = new Random(20261215);
        for (var i = 0; i < 44; i++)
        {
            var angle = random.NextDouble() * Math.PI * 2;
            var radius = 150 + random.NextDouble() * 90;
            var size = 1.8 + random.NextDouble() * 3.0;
            var ember = new Ellipse
            {
                Width = size,
                Height = size,
                Fill = new SolidColorBrush(Color.FromArgb(255, 255, 205, 128)),
                Opacity = 0,
                IsHitTestVisible = false,
            };

            if (i % 5 == 0)
            {
                ember.Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = Color.FromRgb(255, 168, 64),
                    BlurRadius = 9,
                    ShadowDepth = 0,
                    Opacity = 0.95,
                };
            }

            SparkLayer.Children.Add(ember);
            _sparks.Add(new Spark
            {
                Shape = ember,
                Kind = SparkKind.Gather,
                StartX = CenterX + Math.Cos(angle) * radius,
                StartY = CenterY + Math.Sin(angle) * radius * 0.75,
                Delay = GatherStartMs + random.NextDouble() * 300,
                Duration = 620 + random.NextDouble() * 320,
                Seed = random.NextDouble() * Math.PI * 2,
            });
        }
    }

    /// <summary>打铁瞬间溅出的火星：初速向外、受重力下坠，落地的声音在 LandMs 响起。</summary>
    private void SpawnClashSparks()
    {
        var random = new Random(7614);
        for (var i = 0; i < 54; i++)
        {
            var angle = -Math.PI * 0.85 + random.NextDouble() * Math.PI * 1.7;
            var speed = 120 + random.NextDouble() * 320;
            var size = 1.6 + random.NextDouble() * 3.4;
            var ember = new Ellipse
            {
                Width = size,
                Height = size,
                Fill = new SolidColorBrush(Color.FromArgb(255, 255, 224, 158)),
                Opacity = 0,
                IsHitTestVisible = false,
            };

            if (i % 4 == 0)
            {
                ember.Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = Color.FromRgb(255, 150, 40),
                    BlurRadius = 10,
                    ShadowDepth = 0,
                    Opacity = 1,
                };
            }

            SparkLayer.Children.Add(ember);
            _sparks.Add(new Spark
            {
                Shape = ember,
                Kind = SparkKind.Burst,
                StartX = CenterX,
                StartY = CenterY,
                VelocityX = Math.Cos(angle) * speed,
                VelocityY = Math.Sin(angle) * speed - 90,
                Delay = ClashMs,
                Duration = 520 + random.NextDouble() * 420,
                Seed = random.NextDouble(),
            });
        }
    }

    private void OnTick(object? sender, EventArgs e)
    {
        var ms = _clock.Elapsed.TotalMilliseconds;

        if (IsVideoMode && !_fallback)
        {
            RootGrid.Opacity = 1;
            // 坏文件、缺解码器或本机没装 Media Foundation 时事件可能一个都不来，
            // 超时就直接退回内置动画，别把启动卡在黑屏上。
            if (ms >= VideoMaxMs || (!_videoOpened && ms >= VideoOpenTimeoutMs))
            {
                StartBuiltinFallback();
            }

            return;
        }

        RootGrid.Opacity = Math.Clamp(ms / FadeInMs, 0, 1);

        // ① 抡进来：镐从左侧、锄从右侧，越靠近越快，最后几乎砸在中心。
        var fly = Math.Clamp((ms - InStartMs) / (ClashMs - InStartMs), 0, 1);
        var approach = fly * fly;
        var recoil = Math.Max(0, Math.Min(1, (ms - ClashMs) / 260));
        var bounce = Math.Sin(recoil * Math.PI) * 14;

        PickShift.X = -300 * (1 - approach) - 30 - bounce;
        PickShift.Y = 96 * (1 - approach) + 6;
        PickRotate.Angle = -96 + 82 * approach;
        PickImage.Opacity = Math.Clamp(ms / 260.0, 0, 1);

        HoeShift.X = 300 * (1 - approach) + 30 + bounce;
        HoeShift.Y = 96 * (1 - approach) + 6;
        HoeRotate.Angle = 96 - 82 * approach;
        HoeImage.Opacity = Math.Clamp(ms / 260.0, 0, 1);

        // ② 敲击瞬间：白闪 + 打铁声 + 溅火星，落地声稍晚一点。
        if (ms >= ClashMs && !_clangPlayed)
        {
            _clangPlayed = true;
            SpawnClashSparks();
            TryPlay(_clangSound);
        }

        var flash = Math.Clamp((ms - ClashMs) / 240, 0, 1);
        Flash.Opacity = flash <= 0 || flash >= 1 ? 0 : 0.95 * Math.Pow(1 - flash, 2);

        if (ms >= LandMs && !_landPlayed)
        {
            _landPlayed = true;
            TryPlay(_sparkSound);
        }

        UpdateSparks(ms);

        // ③ 工具相交定型：工具淡出、徽章顶上来，光晕推满。
        var emblem = Math.Clamp((ms - EmblemStartMs) / 320, 0, 1);
        if (emblem > 0)
        {
            var pop = EaseOutBack(emblem);
            EmblemScale.ScaleX = 0.6 + 0.4 * pop;
            EmblemScale.ScaleY = 0.6 + 0.4 * pop;
            Emblem.Opacity = Math.Clamp(emblem * 1.5, 0, 1);
            PickImage.Opacity = Math.Clamp(1 - emblem * 1.6, 0, 1);
            HoeImage.Opacity = Math.Clamp(1 - emblem * 1.6, 0, 1);
            Glow.Opacity = 0.7 * Math.Clamp(emblem * 1.6, 0, 1);
            GlowScale.ScaleX = 0.5 + 0.7 * emblem;
            GlowScale.ScaleY = 0.5 + 0.7 * emblem;
        }
        else if (ms >= ClashMs)
        {
            // 敲击后到定型前，光晕先跟着火星亮一点。
            Glow.Opacity = 0.35 * Math.Clamp((ms - ClashMs) / 200, 0, 1);
            GlowScale.ScaleX = 0.45;
            GlowScale.ScaleY = 0.45;
        }

        var title = Math.Clamp((ms - TitleStartMs) / TitleMs, 0, 1);
        if (title > 0)
        {
            TitleText.Opacity = title;
            TitleShift.Y = 16 * (1 - EaseOutCubic(title));
            SubText.Opacity = Math.Clamp((ms - TitleStartMs - 240) / 420, 0, 1);
            Hint.Opacity = Math.Clamp((ms - TitleStartMs - 520) / 420, 0, 1) * 0.75;
        }

        if (ms >= HoldUntilMs)
        {
            BeginClose();
        }
        else if (ms >= HoldUntilMs - FadeOutMs)
        {
            RootGrid.Opacity = Math.Clamp((HoldUntilMs - ms) / FadeOutMs, 0, 1);
        }
    }

    private void UpdateSparks(double ms)
    {
        foreach (var spark in _sparks)
        {
            var local = Math.Clamp((ms - spark.Delay) / spark.Duration, 0, 1);
            if (local <= 0)
            {
                spark.Shape.Opacity = 0;
                continue;
            }

            if (local >= 1)
            {
                spark.Shape.Opacity = 0;
                continue;
            }

            double x;
            double y;
            if (spark.Kind == SparkKind.Burst)
            {
                var seconds = (ms - spark.Delay) / 1000.0;
                x = spark.StartX + spark.VelocityX * seconds;
                y = spark.StartY + spark.VelocityY * seconds + 0.5 * 720 * seconds * seconds;
                spark.VelocityY += 8;
            }
            else
            {
                var eased = EaseInCubic(local);
                var swirl = Math.Sin(local * Math.PI * 2 + spark.Seed) * 16 * (1 - eased);
                x = spark.StartX + (CenterX - spark.StartX) * eased + swirl;
                y = spark.StartY + (CenterY - spark.StartY) * eased;
            }

            Canvas.SetLeft(spark.Shape, x);
            Canvas.SetTop(spark.Shape, y);

            var fade = Math.Sin(local * Math.PI);
            spark.Shape.Opacity = Math.Clamp(fade * 1.2, 0, 1);
        }
    }

    private void BeginClose()
    {
        if (_closing)
        {
            return;
        }

        _closing = true;
        _timer.Stop();
        try
        {
            if (IsVideoMode && !_fallback)
            {
                VideoPlayer.Stop();
                VideoPlayer.Source = null;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            // 播放器已经释放时关闭照常进行。
        }

        Close();
    }

    private static void TryPlay(SoundPlayer? player)
    {
        if (player is null)
        {
            return;
        }

        try
        {
            player.Play();
        }
        catch (Exception ex) when (ex is InvalidOperationException or FileNotFoundException or IOException)
        {
            // 没有声卡或被系统拦下时静音继续，动画不因此中断。
        }
    }

    private static SoundPlayer? LoadSound(string name)
    {
        try
        {
            var stream = Application.GetResourceStream(new Uri($"pack://application:,,,/assets/{name}", UriKind.Absolute));
            return stream is null ? null : new SoundPlayer(stream.Stream);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UriFormatException)
        {
            return null;
        }
    }

    private static BitmapImage LoadPackImage(string relative)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.UriSource = new Uri($"pack://application:,,,/{relative}", UriKind.Absolute);
        image.EndInit();
        image.Freeze();
        return image;
    }

    private static ImageSource? TryLoadImage(string path)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            image.UriSource = new Uri(path, UriKind.Absolute);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or ArgumentException or UriFormatException)
        {
            // 自定义图坏了不影响启动，回落到内置徽章。
            return null;
        }
    }

    private static double EaseOutCubic(double t) => 1 - Math.Pow(1 - t, 3);

    private static double EaseInCubic(double t) => t * t * t;

    private static double EaseOutBack(double t)
    {
        const double c1 = 1.70158;
        const double c3 = c1 + 1;
        return 1 + c3 * Math.Pow(t - 1, 3) + c1 * Math.Pow(t - 1, 2);
    }

    private enum SparkKind
    {
        Burst,
        Gather,
    }

    private sealed class Spark
    {
        public Ellipse Shape { get; set; } = null!;
        public SparkKind Kind { get; set; }
        public double StartX { get; set; }
        public double StartY { get; set; }
        public double VelocityX { get; set; }
        public double VelocityY { get; set; }
        public double Delay { get; set; }
        public double Duration { get; set; }
        public double Seed { get; set; }
    }
}