using System.Buffers;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Styling;
using Avalonia.Threading;
using KeyAsio.ViewModels;
using SkiaSharp;

namespace KeyAsio.Views.Controls;

public partial class SupporterSphere : Control
{
    private static readonly Comparison<SphereTag> s_zOrderComparer = (a, b) => a.Z.CompareTo(b.Z);

    // Cached immutable typeface
    private static readonly SKTypeface s_defaultTypeface = SKTypeface.FromFamilyName(null, SKFontStyle.Bold);

    private readonly List<SphereTag> _tags = new();
    private TagSnapshot? _snapshot;
    private INotifyCollectionChanged? _subscribedCollection;
    private TopLevel? _cachedTopLevel;

    // Rotation state
    private double _currentVelocityX;
    private double _currentVelocityY;

    // Configuration
    private double _radius = 150;
    private const double Friction = 0.95;
    private const double AutoRotationSpeed = 0.02;
    private const double Sensitivity = 0.005;

    // Interaction state
    private bool _isDragging;
    private Point _lastMousePosition;
    private long _lastMoveTicks;

    // Lifecycle & animation state
    private bool _isAttached;
    private bool _isRunning;
    private bool _frameScheduled;
    private bool _tagsDirty;
    private TimeSpan _lastFrameTime = TimeSpan.Zero;

    [GeneratedStyledProperty]
    public partial System.Collections.IEnumerable? ItemsSource { get; set; }

    public SupporterSphere()
    {
        // Enable ClipToBounds to avoid drawing outside control bounds and improve compositor efficiency
        ClipToBounds = true;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new SupporterSphereAutomationPeer(this);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        _isAttached = true;
        _cachedTopLevel = TopLevel.GetTopLevel(this);

        ActualThemeVariantChanged += OnActualThemeVariantChanged;
        SubscribeCollection(ItemsSource as INotifyCollectionChanged);

        if (!_isRunning)
        {
            _lastFrameTime = TimeSpan.Zero;
            _isRunning = true;
            EnsureFrameLoop();
        }

        UpdateTags();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _isAttached = false;
        _isRunning = false;
        _tagsDirty = false;
        _isDragging = false;
        _cachedTopLevel = null;

        ActualThemeVariantChanged -= OnActualThemeVariantChanged;
        UnsubscribeCollection();

        ReleaseSnapshotAndClearTags();

        base.OnDetachedFromVisualTree(e);
    }

    private void EnsureFrameLoop()
    {
        if (!_isRunning || _frameScheduled || _cachedTopLevel == null) return;
        _frameScheduled = true;
        _cachedTopLevel.RequestAnimationFrame(OnFrame);
    }

    private void OnFrame(TimeSpan timestamp)
    {
        _frameScheduled = false;
        if (!_isRunning) return;

        if (_lastFrameTime != TimeSpan.Zero)
        {
            double deltaMs = (timestamp - _lastFrameTime).TotalMilliseconds;

            double scale = deltaMs / 16.666; // Target 60fps => ~16.66ms
            scale = Math.Clamp(scale, 0.1, 4.0); // Clamp scale to avoid huge jumps if lag spike

            if (!_isDragging)
            {
                ApplyInertia(scale);
            }
        }

        _lastFrameTime = timestamp;
        EnsureFrameLoop();
    }

    private void ApplyInertia(double scale)
    {
        // 1. Apply friction
        double frictionFactor = Math.Pow(Friction, scale);
        _currentVelocityX *= frictionFactor;
        _currentVelocityY *= frictionFactor;

        // 2. Switch to auto-rotation when velocity is very low
        if (Math.Abs(_currentVelocityX) < 0.0001 && Math.Abs(_currentVelocityY) < 0.0001)
        {
            _currentVelocityY = AutoRotationSpeed;
            _currentVelocityX = 0;
        }

        // 3. Compute frame rotation
        double rotX = _currentVelocityX * scale;
        double rotY = _currentVelocityY * scale;

        // 4. Apply rotation
        PerformRotation(rotX, rotY);

        // 5. Request redraw
        InvalidateVisual();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ItemsSourceProperty)
        {
            if (_isAttached)
            {
                SubscribeCollection(change.NewValue as INotifyCollectionChanged);
                UpdateTags();
            }
        }
        else if (change.Property == BoundsProperty)
        {
            double newRadius = Math.Min(Bounds.Width, Bounds.Height) / 2 * 0.8;
            RescaleTags(newRadius);
        }
    }

    private void SubscribeCollection(INotifyCollectionChanged? collection)
    {
        if (ReferenceEquals(_subscribedCollection, collection)) return;
        UnsubscribeCollection();

        if (collection != null)
        {
            collection.CollectionChanged += OnCollectionChanged;
            _subscribedCollection = collection;
        }
    }

    private void UnsubscribeCollection()
    {
        if (_subscribedCollection != null)
        {
            _subscribedCollection.CollectionChanged -= OnCollectionChanged;
            _subscribedCollection = null;
        }
    }

    private void OnActualThemeVariantChanged(object? sender, EventArgs e)
    {
        if (_isAttached)
        {
            UpdateTags();
        }
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        ScheduleTagUpdate();
    }

    private void ScheduleTagUpdate()
    {
        if (_tagsDirty || !_isAttached) return;
        _tagsDirty = true;
        Dispatcher.UIThread.Post(() =>
        {
            if (!_tagsDirty || !_isAttached) return;
            _tagsDirty = false;
            UpdateTags();
        }, DispatcherPriority.Render);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        _isDragging = true;
        _lastMousePosition = e.GetPosition(this);
        _lastMoveTicks = DateTime.UtcNow.Ticks;
        e.Pointer.Capture(this);

        _currentVelocityX = 0;
        _currentVelocityY = 0;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_isDragging)
        {
            var currentPos = e.GetPosition(this);
            double deltaX = currentPos.X - _lastMousePosition.X;
            double deltaY = currentPos.Y - _lastMousePosition.Y;
            long nowTicks = DateTime.UtcNow.Ticks;

            // 1. Direct manipulation rotation
            double rotY = -deltaX * Sensitivity;
            double rotX = -deltaY * Sensitivity;

            PerformRotation(rotX, rotY);
            InvalidateVisual();

            // 2. Time-based physics velocity
            double dtMs = (nowTicks - _lastMoveTicks) / 10000.0;
            if (dtMs < 1.0) dtMs = 1.0;

            double instantVelY = (rotY / dtMs) * 16.666;
            double instantVelX = (rotX / dtMs) * 16.666;

            // Exponential moving average (EMA) smoothing
            const double alpha = 0.3;
            _currentVelocityY = _currentVelocityY * (1 - alpha) + instantVelY * alpha;
            _currentVelocityX = _currentVelocityX * (1 - alpha) + instantVelX * alpha;

            _lastMousePosition = currentPos;
            _lastMoveTicks = nowTicks;
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);

        if ((DateTime.UtcNow.Ticks - _lastMoveTicks) / 10000.0 > 50)
        {
            _currentVelocityX = 0;
            _currentVelocityY = 0;
        }

        _isDragging = false;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _isDragging = false;
        e.Pointer.Capture(null);
    }

    private void ReleaseSnapshotAndClearTags()
    {
        var oldSnapshot = _snapshot;
        _snapshot = null;
        _tags.Clear();
        oldSnapshot?.Release();
    }

    private void RescaleTags(double newRadius)
    {
        double oldRadius = _radius;
        _radius = newRadius;

        if (_tags.Count == 0)
        {
            InvalidateVisual();
            return;
        }

        if (oldRadius > 0 && newRadius > 0)
        {
            double ratio = newRadius / oldRadius;
            for (int i = 0; i < _tags.Count; i++)
            {
                var tag = _tags[i];
                tag.X *= ratio;
                tag.Y *= ratio;
                tag.Z *= ratio;
            }
        }
        else if (newRadius > 0)
        {
            LayoutTagsOnSphere();
        }

        InvalidateVisual();
    }

    private void LayoutTagsOnSphere()
    {
        int count = _tags.Count;
        for (int i = 0; i < count; i++)
        {
            // Fibonacci Sphere Algorithm
            double phi = Math.Acos(-1.0 + (2.0 * i + 1.0) / count);
            double theta = Math.Sqrt(count * Math.PI) * phi;

            var tag = _tags[i];
            tag.X = _radius * Math.Cos(theta) * Math.Sin(phi);
            tag.Y = _radius * Math.Sin(theta) * Math.Sin(phi);
            tag.Z = _radius * Math.Cos(phi);
        }

        _tags.Sort(s_zOrderComparer);
    }

    private void UpdateTags()
    {
        _tagsDirty = false;

        if (ItemsSource == null)
        {
            ReleaseSnapshotAndClearTags();
            InvalidateVisual();
            return;
        }

        var items = ItemsSource.Cast<object>().ToList();
        int count = items.Count;
        if (count == 0)
        {
            ReleaseSnapshotAndClearTags();
            InvalidateVisual();
            return;
        }

        var isDarkMode = this.ActualThemeVariant == ThemeVariant.Dark;
        using var tagBgPaint = new SKPaint
        {
            Color = isDarkMode
                ? new SKColor(16, 16, 16, 48)
                : new SKColor(242, 242, 242, 210),
            Style = SKPaintStyle.Fill,
            IsAntialias = true
        };

        double renderScale = Math.Max(1.0, _cachedTopLevel?.RenderScaling ?? 1.0);
        var images = new List<SKImage?>(count);
        var newTags = new List<SphereTag>(count);

        for (int i = 0; i < count; i++)
        {
            var tag = CreateTag(items[i], isDarkMode, tagBgPaint, renderScale, images.Count, out var image);
            if (tag == null || image == null) continue;

            images.Add(image);
            newTags.Add(tag);
        }

        var newSnapshot = images.Count > 0 ? new TagSnapshot(images.ToArray()) : null;

        _tags.Clear();
        _tags.AddRange(newTags);
        if (_tags.Count > 0)
        {
            LayoutTagsOnSphere();
        }

        var oldSnapshot = _snapshot;
        _snapshot = newSnapshot;
        oldSnapshot?.Release();

        InvalidateVisual();
    }

    private static SphereTag? CreateTag(
        object item,
        bool isDarkMode,
        SKPaint tagBgPaint,
        double renderScale,
        int imageIndex,
        out SKImage? image)
    {
        image = null;

        string text = item.ToString() ?? "";
        SKColor color = isDarkMode
            ? new SKColor(0xE0C0C0C0)
            : new SKColor(30, 30, 30, 210);
        float fontSize = 12;

        if (item is SupporterItem supporter)
        {
            text = supporter.Name;
            if (supporter.Tier.Contains("Gold", StringComparison.OrdinalIgnoreCase))
            {
                color = isDarkMode ? SKColors.Gold : SKColors.DarkGoldenrod;
                fontSize = 20;
            }
            else if (supporter.Tier.Contains("Silver", StringComparison.OrdinalIgnoreCase))
            {
                color = isDarkMode ? SKColors.Cornsilk : SKColors.SlateGray;
                fontSize = 16;
            }
        }

        using var font = new SKFont
        {
            Size = fontSize,
            Typeface = s_defaultTypeface
        };

        float textWidth = font.MeasureText(text);
        font.GetFontMetrics(out var metrics);
        float textHeight = metrics.Descent - metrics.Ascent;

        const float paddingH = 8;
        const float paddingV = 3;

        float dipWidth = MathF.Ceiling(textWidth + paddingH * 2);
        float dipHeight = MathF.Ceiling(textHeight + paddingV * 2);

        int imgWidth = (int)Math.Ceiling(dipWidth * renderScale);
        int imgHeight = (int)Math.Ceiling(dipHeight * renderScale);
        if (imgWidth <= 0 || imgHeight <= 0)
        {
            return null;
        }

        using var surface = SKSurface.Create(new SKImageInfo(imgWidth, imgHeight));
        if (surface == null)
        {
            return null;
        }

        using var textPaint = new SKPaint
        {
            Color = color,
            IsAntialias = true
        };

        surface.Canvas.Clear(SKColors.Transparent);
        surface.Canvas.Scale((float)renderScale);

        var rect = new SKRect(0, 0, dipWidth, dipHeight);
        surface.Canvas.DrawRoundRect(rect, 6, 6, tagBgPaint);

        float textX = paddingH;
        float textY = paddingV - metrics.Ascent;

        surface.Canvas.DrawText(text, textX, textY, SKTextAlign.Left, font, textPaint);

        image = surface.Snapshot();

        return new SphereTag
        {
            ImageIndex = imageIndex,
            Width = dipWidth,
            Height = dipHeight
        };
    }

    private void PerformRotation(double rotX, double rotY)
    {
        if (_tags.Count == 0 || _radius <= 0) return;

        double sinX = Math.Sin(rotX);
        double cosX = Math.Cos(rotX);
        double sinY = Math.Sin(rotY);
        double cosY = Math.Cos(rotY);

        for (var i = 0; i < _tags.Count; i++)
        {
            var tag = _tags[i];
            double x = tag.X;
            double y = tag.Y;
            double z = tag.Z;

            // 1. Rotate around Y axis (Horizontal drag affects X and Z)
            double x1 = x * cosY - z * sinY;
            double z1 = z * cosY + x * sinY;

            // 2. Rotate around X axis (Vertical drag affects Y and Z)
            double y2 = y * cosX - z1 * sinX;
            double z2 = z1 * cosX + y * sinX;

            // Update mutable coordinates
            tag.X = x1;
            tag.Y = y2;
            tag.Z = z2;

            // 3. Normalize to radius (prevent floating point drift)
            double len = Math.Sqrt(tag.X * tag.X + tag.Y * tag.Y + tag.Z * tag.Z);
            if (len > 0)
            {
                double s = _radius / len;
                tag.X *= s;
                tag.Y *= s;
                tag.Z *= s;
            }
        }

        _tags.Sort(s_zOrderComparer);
    }

    public override void Render(DrawingContext context)
    {
        var localBounds = new Rect(Bounds.Size);
        // Ensure hit-testing works across the entire control even when empty or between tags
        context.FillRectangle(Brushes.Transparent, localBounds);

        var op = CreateDrawOperation(localBounds);
        if (op != null)
        {
            context.Custom(op);
        }
    }

    internal bool RenderToCanvas(SKCanvas canvas, double currentOpacity)
    {
        using var op = CreateDrawOperation(new Rect(Bounds.Size));
        if (op == null) return false;
        op.RenderToCanvas(canvas, currentOpacity);
        return true;
    }

    private SphereDrawOperation? CreateDrawOperation(Rect localBounds)
    {
        if (localBounds.Width <= 0 || localBounds.Height <= 0) return null;

        var snapshot = _snapshot;
        var count = _tags.Count;
        double radius = _radius;
        if (snapshot == null || count == 0 || radius <= 0) return null;

        if (!snapshot.TryAddRef()) return null;

        double cx = localBounds.Width / 2;
        double cy = localBounds.Height / 2;

        var pool = ArrayPool<TagRenderData>.Shared;
        var dataArray = pool.Rent(count);

        int renderCount = 0;

        for (var i = 0; i < count; i++)
        {
            var tag = _tags[i];
            var image = snapshot[tag.ImageIndex];
            if (image == null) continue;

            // Perspective Scale
            double tagScale = (radius * 2 + tag.Z) / (radius * 3);
            // Opacity
            double alpha = (tag.Z + radius) / (2 * radius);

            if (count >= 1000)
            {
                if (tagScale < 0.45) continue;
                if (alpha < 0.45) continue;
            }
            else if (count >= 500)
            {
                if (tagScale < 0.3) continue;
                if (alpha < 0.3) continue;
            }
            else
            {
                if (tagScale < 0.1) continue;
                if (alpha < 0.0666666666) continue;
            }

            double opacity = Math.Clamp(alpha + 0.2, 0.2, 1.0);

            float x = (float)(cx + tag.X);
            float y = (float)(cy + tag.Y);
            float s = (float)tagScale;

            dataArray[renderCount++] = new TagRenderData(
                image,
                x,
                y,
                tag.Width,
                tag.Height,
                s,
                (float)opacity
            );
        }

        if (renderCount == 0)
        {
            pool.Return(dataArray, clearArray: true);
            snapshot.Release();
            return null;
        }

        return new SphereDrawOperation(localBounds, snapshot, dataArray, renderCount);
    }

    private sealed class TagSnapshot : IDisposable
    {
        private readonly SKImage?[] _images;
        private int _refCount = 1;

        public TagSnapshot(SKImage?[] images)
        {
            _images = images;
        }

        public SKImage? this[int index] => _images[index];

        public bool TryAddRef()
        {
            while (true)
            {
                int current = Volatile.Read(ref _refCount);
                if (current <= 0) return false;
                if (Interlocked.CompareExchange(ref _refCount, current + 1, current) == current)
                    return true;
            }
        }

        public void Release()
        {
            if (Interlocked.Decrement(ref _refCount) == 0)
            {
                for (int i = 0; i < _images.Length; i++)
                {
                    _images[i]?.Dispose();
                    _images[i] = null;
                }
            }
        }

        public void Dispose() => Release();
    }

    private readonly struct TagRenderData
    {
        public readonly SKImage? Image;
        public readonly float X;
        public readonly float Y;
        public readonly float Width;
        public readonly float Height;
        public readonly float Scale;
        public readonly float Opacity;

        public TagRenderData(SKImage image, float x, float y, float width, float height, float scale, float opacity)
        {
            Image = image;
            X = x;
            Y = y;
            Width = width;
            Height = height;
            Scale = scale;
            Opacity = opacity;
        }
    }

    private sealed class SphereDrawOperation : ICustomDrawOperation
    {
        private static readonly ThreadLocal<SKPaint> s_paintCache = new(() => new SKPaint
        {
            IsAntialias = true
        });

        private readonly TagSnapshot _snapshot;
        private readonly TagRenderData[] _rentedData;
        private readonly int _count;
        private int _disposed;

        public Rect Bounds { get; }

        public SphereDrawOperation(Rect bounds, TagSnapshot snapshot, TagRenderData[] rentedData, int count)
        {
            Bounds = bounds;
            _snapshot = snapshot;
            _rentedData = rentedData;
            _count = count;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            ArrayPool<TagRenderData>.Shared.Return(_rentedData, clearArray: true);
            _snapshot.Release();
        }

        public bool HitTest(Point p) => Bounds.Contains(p);

        public bool Equals(ICustomDrawOperation? other) => false;

        public void Render(ImmediateDrawingContext context)
        {
            if (Volatile.Read(ref _disposed) != 0) return;

            var leaseFeature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (leaseFeature == null) return;

            using var lease = leaseFeature.Lease();
            RenderToCanvas(lease.SkCanvas, lease.CurrentOpacity);
        }

        internal void RenderToCanvas(SKCanvas canvas, double currentOpacity)
        {
            if (Volatile.Read(ref _disposed) != 0) return;

            var opacity = Math.Clamp(currentOpacity, 0.0, 1.0);
            if (!(opacity > 0.0)) return;
            if (Bounds.Width <= 0 || Bounds.Height <= 0) return;

            using SKPaint? layerPaint = opacity < 1.0
                ? new SKPaint { ColorF = new SKColorF(0f, 0f, 0f, (float)opacity) }
                : null;

            int? restoreCount = null;
            if (layerPaint != null)
            {
                var layerBounds = SKRect.Create(
                    (float)Bounds.X,
                    (float)Bounds.Y,
                    (float)Bounds.Width,
                    (float)Bounds.Height);
                restoreCount = canvas.SaveLayer(layerBounds, layerPaint);
            }

            try
            {
                var paint = s_paintCache.Value!;

                for (var i = 0; i < _count; i++)
                {
                    ref readonly var tag = ref _rentedData[i];
                    if (tag.Image == null) continue;

                    paint.Color = SKColors.White.WithAlpha((byte)(255 * tag.Opacity));

                    var w = tag.Width * tag.Scale;
                    var h = tag.Height * tag.Scale;

                    var dest = SKRect.Create(
                        tag.X - w / 2.0f,
                        tag.Y - h / 2.0f,
                        w,
                        h);

                    canvas.DrawImage(tag.Image, dest, new SKSamplingOptions(SKFilterMode.Linear), paint);
                }
            }
            finally
            {
                if (restoreCount.HasValue)
                {
                    canvas.RestoreToCount(restoreCount.Value);
                }
            }
        }
    }

    private sealed class SphereTag
    {
        public required int ImageIndex { get; init; }
        public required float Width { get; init; }
        public required float Height { get; init; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }
    }

    private sealed class SupporterSphereAutomationPeer(SupporterSphere owner) : ControlAutomationPeer(owner)
    {
        protected override string GetNameCore()
        {
            var name = AutomationProperties.GetName(owner);
            return !string.IsNullOrEmpty(name) ? name : "Supporters";
        }
    }
}
