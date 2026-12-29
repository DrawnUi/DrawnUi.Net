using System.Buffers;
using System.Collections.Concurrent;
using HarfBuzzSharp;
using SkiaSharp.HarfBuzz;
using static System.Net.Mime.MediaTypeNames;


#if BROWSER || DRAWNUI_NET
    using Font = DrawnUi.Draw.Font;
    using PropertyChangingArgs = System.ComponentModel.PropertyChangingEventArgs;
#else
    using Font = Microsoft.Maui.Font;
    using PropertyChangingArgs = Microsoft.Maui.Controls.PropertyChangingEventArgs;
#endif

namespace DrawnUi.Draw
{
    //todo add accesibility features


    /// <summary>
    /// A high-performance text rendering control that provides advanced text formatting,
    /// layout, and styling capabilities using SkiaSharp for rendering.
    /// Default cache is SkiaCacheType.Operations
    /// </summary>
    /// <remarks>
    /// SkiaLabel offers rich text formatting with features including:
    /// - Multi-line text with various alignment options
    /// - Rich text styling with spans for portions of text
    /// - Text shadows and gradient effects
    /// - Font customization including weight, family, and size
    /// - Emoji rendering support
    /// - Text transformation and decoration
    /// - Line height and spacing control
    /// - Text measurement and truncation
    /// 
    /// Performance is optimized through text layout caching, glyph measurement caching,
    /// and intelligent rendering that only processes visible portions of text.
    /// </remarks>
    [ContentProperty("Spans")]
    [DebuggerDisplay("{DebuggerDisplay,nq}")]
    public partial class SkiaLabel : SkiaControl, ISkiaGestureListener, IText
    {
        private static IFontRegistrar _registrar;
        public static IFontRegistrar FontRegistrar
        {
            get
            {
                if (_registrar == null)
                {
                    _registrar = Super.Services.GetService<IFontRegistrar>();
                }
                return _registrar;
            }
        }

        private string DebuggerDisplay
        {
            get
            {
                if (string.IsNullOrEmpty(Text))
                    return "[Empty]";

                return Text.Length <= 16 ? Text : Text.Substring(0, 16) + "...";
            }
        }

        #region INFRASTRUCTURE

        /// <summary>
        /// Use main thread to handle spans collection changes properly
        /// </summary>
        /// <param name="spans"></param>
        protected virtual void ReplaceSpans(IEnumerable<TextSpan> spans)
        {
            lock (LockSetup)
            {
                if (_spans != null)
                {
                    _spans.Clear();
                    _spans.AddRange(spans);
                }
            }
        }

        public override void OnDisposing()
        {
            if (_spans != null)
            {
                lock (LockSetup)
                {
                    _spans.CollectionChanged -= OnCollectionChanged;
                    foreach (var span in _spans)
                    {
                        DisposeObject(span);
                    }

                    _spans.Clear();
                }
            }

            DisposeFallbackRuns();

            AttachSelectionKeys(false);
            _selectionPaint?.Dispose();
            _selectionPaint = null;

            CleanAllocations();

            base.OnDisposing();
        }

        /// <summary>
        /// Not used by the label: set <see cref="FontFamily"/>, <see cref="FontSize"/> and <see cref="FontWeight"/>.
        /// </summary>
        public Font Font { get; }

        public static Color DebugColor = Colors.Transparent;
        //public static Color DebugColor = Color.Parse("#22ff0000");

        public static bool DebugSpans = false;

        void Constructor()
        {
            _spans.CollectionChanged += OnCollectionChanged;

            UpdateFont();

            UseCache = SkiaCacheType.Operations;
        }

        public SkiaLabel() : base()
        {
            Constructor();
        }

        public SkiaLabel(string text) : base()
        {
            Constructor();

            Text = text;
        }

        public override void Invalidate()
        {
            ResetTextCalculations(); //force recalc

            base.Invalidate();

            Update();
        }

        public override void CalculateMargins()
        {
            base.CalculateMargins();

            ResetTextCalculations();
        }


        protected override void OnLayoutReady()
        {
            base.OnLayoutReady();

            if (AutoSize != AutoSizeType.None)
                Invalidate();
        }

        public override void OnScaleChanged()
        {
            UpdateFont();
        }

        public override bool CanDraw
        {
            get
            {
                if (string.IsNullOrEmpty(Text))
                {
                    return DrawWhenEmpty && base.CanDraw;
                }

                return base.CanDraw;
            }
        }

        public override void ApplyBindingContext()
        {
            lock (LockSetup)
            {
                base.ApplyBindingContext();

                for (int i = 0; i < Spans.Count; i++)
                    SetInheritedBindingContext(Spans[i], BindingContext);
            }
        }

        protected override void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            base.OnPropertyChanged(propertyName);

            if (propertyName.IsEither(nameof(Spans)))
            {
                InvalidateMeasure();
            }
        }

        public override string ToString()
        {
            lock (LockSetup)
            {
                if (Spans.Count > 0)
                {
                    // Use pooled StringBuilder to avoid allocation
                    using var pooledSb = PooledStringBuilder.Get();
                    var sb = pooledSb.StringBuilder;
                    foreach (var span in Spans)
                    {
                        sb.Append(span.Text);
                    }

                    return sb.ToString();
                }

                return this.TextInternal;
            }
        }

        #endregion

        #region SPANS

        /// <summary>
        /// Gets the collection of text spans for rich text formatting.
        /// </summary>
        /// <remarks>
        /// Spans allow you to apply different styling to portions of text within the label.
        /// Each TextSpan can have its own:
        /// 
        /// - Text content
        /// - Font attributes (weight, family, size)
        /// - Text color
        /// - Background color
        /// - Text decorations (underline, strikethrough)
        /// - Custom styles
        /// 
        /// Spans are rendered in the order they appear in the collection.
        /// 
        /// Example XAML usage:
        /// <code>
        /// &lt;draw:SkiaLabel&gt;
        ///     &lt;draw:SkiaLabel.Spans&gt;
        ///         &lt;draw:TextSpan Text="This is " /&gt;
        ///         &lt;draw:TextSpan Text="bold" IsBold="True" TextColor="Red" /&gt;
        ///         &lt;draw:TextSpan Text=" text" /&gt;
        ///     &lt;/draw:SkiaLabel.Spans&gt;
        /// &lt;/draw:SkiaLabel&gt;
        /// </code>
        /// 
        /// When spans are used, the Text property is ignored. To reset to using
        /// the Text property, clear the Spans collection.
        /// </remarks>
        public IList<TextSpan> Spans => _spans;


        void OnCollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            var newItems = e.NewItems as IEnumerable<TextSpan>;

            if (e.OldItems != null)
            {
                foreach (object item in e.OldItems)
                {
                    var bo = item as TextSpan;
                    if (bo != null)
                    {
                        bo.Parent = null;
                        bo.PropertyChanging -= OnItemPropertyChanging;
                        bo.PropertyChanged -= OnItemPropertyChanged;
                        if (newItems == null || newItems != null && !newItems.Contains(bo))
                        {
                            DisposeObject(bo);
                        }
                    }
                }
            }

            if (e.NewItems != null)
            {
                foreach (object item in e.NewItems)
                {
                    var bo = item as TextSpan;
                    if (bo != null)
                    {
                        bo.Parent = this;
                        bo.PropertyChanging += OnItemPropertyChanging;
                        bo.PropertyChanged += OnItemPropertyChanged;
                    }
                }
            }

            OnPropertyChanged(nameof(Spans));
            SpansCollectionChanged?.Invoke(sender, e);
        }

        void OnItemPropertyChanged(object sender, PropertyChangedEventArgs e) => OnPropertyChanged(nameof(Spans));

        void OnItemPropertyChanging(object? sender, PropertyChangingArgs changingEventArgs) => OnPropertyChanging(nameof(Spans));

        protected readonly SpanCollection _spans = new();

        public event NotifyCollectionChangedEventHandler SpansCollectionChanged;

        public class SpanCollection : ObservableRangeCollection<TextSpan>
        {
            protected override void InsertItem(int index, TextSpan item) =>
                base.InsertItem(index, item ?? throw new ArgumentNullException(nameof(item)));

            protected override void SetItem(int index, TextSpan item) =>
                base.SetItem(index, item ?? throw new ArgumentNullException(nameof(item)));

            protected override void ClearItems()
            {
                var removed = new List<TextSpan>(this);
                base.ClearItems();
                base.OnCollectionChanged(
                    new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, removed));
            }
        }

        #endregion

        public override void OnWillDisposeWithChildren()
        {
            base.OnWillDisposeWithChildren();

            SpansCollectionChanged = null;
        }

        #region PAINT

        protected override void Paint(DrawingContext ctx)
        {
            lock (LockSetup)
            {
                _textAlpha = ctx.Alpha;
                base.Paint(ctx);

                var scale = ctx.Scale;
                var rectForChildren = ContractPixelsRectForContent(ctx.Destination, scale, UsePadding);

                if (GliphsInvalidated)
                {
                    //remeasure inside the existing frame
                    Measure(ArrangedDestination.Width, ArrangedDestination.Height, scale);
                    ApplyMeasureResult();
                }

                if (Lines != null)
                {
                    DrawLines(ctx.WithDestination(rectForChildren), PaintDefault, FontDefault, SKPoint.Empty, Lines);

                    if (AccessibilityTextSelectable)
                    {
                        _linesOrigin = new SKPoint(ctx.Destination.Left, ctx.Destination.Top);
                        if (_selectionLength > 0)
                            DrawTextSelection(ctx);
                    }
                }
            }
        }

        protected virtual void SetupDefaultPaint(float scale)
        {
            if (PaintDefault == null)
            {
                PaintDefault = new SKPaint
                {
                    IsAntialias = true, IsDither = true
                };
            }

            if (FontDefault == null)
            {
                FontDefault = new SKFont { LinearMetrics = true }; // unhinted advances: the same widths on every platform
                _fontDefaultSize = -1f;
                _fontDefaultTypeface = null;
                _fontDefaultEmbolden = false;
                _fontDefaultSkewX = float.NaN;
                _fontDefaultEdging = (SKFontEdging)(-1);
                _fontDefaultSubpixel = null;
            }

            PaintDefault.GuardStrokeWidth(ref _paintDefaultStrokeWidth, 0);

            FontDefault.GuardFontSize(ref _fontDefaultSize, (float)Math.Round(FontSize * scale));
            FontDefault.GuardFontTypeface(ref _fontDefaultTypeface, this.TypeFace ?? SkiaFontManager.DefaultTypeface);
            var fakeBold = (this.FontAttributes & FontAttributes.Bold) != 0;
            var textSkewX = (this.FontAttributes & FontAttributes.Italic) != 0 ? -0.25f : 0f;
            FontDefault.GuardFontEmbolden(ref _fontDefaultEmbolden, fakeBold);
            FontDefault.GuardFontSkewX(ref _fontDefaultSkewX, textSkewX);

            FontDefault.GuardFontEdging(ref _fontDefaultEdging,
                Super.FontSubPixelRendering ? SKFontEdging.SubpixelAntialias : SKFontEdging.Antialias);
            FontDefault.GuardFontSubpixel(ref _fontDefaultSubpixel, Super.FontSubPixelRendering);
        }

        // the folded opacity this label draws its text with (FoldsOpacity), 1 when it has its own layer
        float _textAlpha = 1f;

        /// <summary>
        /// Text alone: no background, stroke, drop shadow, selection, span backgrounds, paragraph colors, decorations
        /// or drawn spans, so the opacity goes into the text paints instead of a layer.
        /// </summary>
        public override bool FoldsOpacity
        {
            get
            {
                if (!DrawsAsOwner(typeof(SkiaLabel), nameof(Paint), nameof(DrawLines), nameof(DrawCharacter),
                        nameof(SpanPostDraw), nameof(PaintTintBackground)))
                    return false;

                if (BackgroundColor != null && BackgroundColor.Alpha > 0 || Background != null
                    || StrokeColor.Alpha != 0 && StrokeWidth > 0 || DropShadowColor.Alpha != 0
                    || _selectionLength > 0 || DebugColor != Colors.Transparent || DebugSpans)
                    return false;

                foreach (var span in Spans)
                {
                    if (span is IDrawnTextSpan || span.HasDecorations
                        || span.BackgroundColor != Colors.Transparent || span.ParagraphColor != Colors.Transparent)
                        return false;
                }

                return true;
            }
        }

        // a text paint with the folded opacity, for one draw; the caller puts the color back
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        SKColor FoldTextAlpha(SKPaint paint)
        {
            var color = paint.Color;
            if (_textAlpha < 1f)
                paint.Color = color.WithAlpha((byte)Math.Round(color.Alpha * _textAlpha));
            return color;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        void DrawTextInternal(SKCanvas canvas, string text, float x, float y, SKPaint paint, SKFont font, float scale)
        {
            var color = FoldTextAlpha(paint);
            if (Super.FontSubPixelRendering)
            {
                canvas.DrawText(text, x, y, font, paint);
            }
            else
            {
                canvas.DrawText(text, (int)Math.Round(x), (int)Math.Round(y), font, paint);
            }
            if (_textAlpha < 1f)
                paint.Color = color;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        void DrawTextInternal(SKCanvas canvas, ReadOnlySpan<char> characters, float x, float y, SKPaint paint,
            SKFont font, float scale)
        {
            //SKCanvas.DrawText has no span overload, string is unavoidable here
            DrawTextInternal(canvas, new string(characters), x, y, paint, font, scale);
        }


        /// <summary>
        /// This is called when CharByChar is enabled
        /// You can override it to apply custom effects to every letter
        /// </summary>
        /// <param name="canvas"></param>
        /// <param name="lineIndex"></param>
        /// <param name="letterIndex"></param>
        /// <param name="characters"></param>
        /// <param name="x"></param>
        /// <param name="y"></param>
        /// <param name="paint"></param>
        /// <param name="paintStroke"></param>
        /// <param name="paintDropShadow"></param>
        /// <param name="destination"></param>
        /// <param name="scale"></param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected virtual void DrawCharacter(SKCanvas canvas,
            int lineIndex, int letterIndex,
            ReadOnlySpan<char> characters, float x, float y, SKPaint paint, SKFont font, SKPaint paintStroke, SKFont fontStroke,
            SKPaint paintDropShadow, SKFont fontDropShadow, SKRect destination, float scale)
        {
            DrawText(canvas,
                x, y,
                characters,
                paint, font, paintStroke, fontStroke, paintDropShadow, fontDropShadow, scale);
        }


        public virtual void DrawLines(
            DrawingContext ctx,
            SKPaint paintDefault,
            SKFont fontDefault,
            SKPoint startOffset,
            IEnumerable<TextLine> lines)
        {
            if (paintDefault == null || paintDefault.Color == null)
                return;

            lock (LockSetup)
            {
                SKRect rectDraw = ctx.Destination;
                double scale = ctx.Scale;

                const char SpaceChar = ' ';

                paintDefault.Color = TextColor.ToSKColor();
                paintDefault.BlendMode = this.FillBlendMode;

                var canvas = ctx.Context.Canvas;
                SKPaint paintStroke = null;
                SKFont fontStroke = null;

                if (StrokeColor.Alpha != 0 && StrokeWidth > 0)
                {
                    if (FontStroke == null)
                    {
                        FontStroke = new SKFont { LinearMetrics = true };
                        _fontStrokeSize = -1f;
                        _fontStrokeTypeface = null;
                        _fontStrokeSkewX = float.NaN;
                    }
                    FontStroke.GuardFontSkewX(ref _fontStrokeSkewX, (this.FontAttributes & FontAttributes.Italic) != 0 ? -0.25f : 0);
                    FontStroke.GuardFontSize(ref _fontStrokeSize, fontDefault.Size * _scaleResampleText);
                    PaintStroke.Color = StrokeColor.ToSKColor();
                    PaintStroke.StrokeWidth = (float)(StrokeWidth * 2 * scale);
                    PaintStroke.IsStroke = true;
                    PaintStroke.IsAntialias = paintDefault.IsAntialias;
                    FontStroke.GuardFontTypeface(ref _fontStrokeTypeface, fontDefault.Typeface);

                    paintStroke = PaintStroke;
                    fontStroke = FontStroke;
                }

                SKPaint paintDropShadow = null;
                SKFont fontDropShadow = null;

                if (DropShadowColor.Alpha != 0)
                {
                    if (FontShadow == null)
                    {
                        FontShadow = new SKFont { LinearMetrics = true };
                        _fontShadowSize = -1f;
                        _fontShadowTypeface = null;
                        _fontShadowSkewX = float.NaN;
                    }
                    FontShadow.GuardFontSkewX(ref _fontShadowSkewX, (this.FontAttributes & FontAttributes.Italic) != 0 ? -0.25f : 0);
                    FontShadow.GuardFontSize(ref _fontShadowSize, fontDefault.Size * _scaleResampleText);
                    PaintShadow.Color = DropShadowColor.ToSKColor();
                    PaintShadow.StrokeWidth = (float)(DropShadowSize * 2 * scale);
                    PaintShadow.IsStroke = true;
                    PaintShadow.IsAntialias = paintDefault.IsAntialias;
                    FontShadow.GuardFontTypeface(ref _fontShadowTypeface, fontDefault.Typeface);

                    paintDropShadow = PaintShadow;
                    fontDropShadow = FontShadow;
                }

                if (!GradientByLines)
                {
                    SetupGradient(paintDefault, TextFillGradient, rectDraw);
                    if (paintStroke != null)
                    {
                        SetupGradient(paintStroke, StrokeGradient, rectDraw);
                    }
                }

                if (DebugColor != Colors.Transparent)
                {
                    PaintDeco.Color = DebugColor.ToSKColor();
                    PaintDeco.Style = SKPaintStyle.StrokeAndFill;
                    PaintDeco.StrokeWidth = 0;
                    canvas.DrawRect(rectDraw, PaintDeco);
                }

                int lineNb = 0;

                TextLine[] processLines = (lines is TextLine[] arr) ? arr : lines.ToArray();

                // Clear rectangles in spans
                for (int i = 0; i < Spans.Count; i++)
                {
                    Spans[i].Rects.Clear();
                }

                // Calculate stroke offset to position text within measured bounds
                float strokeOffset = paintStroke != null ? (float)(StrokeWidth * 2 * scale) : 0f;

                // Measurement reserves (DropShadowSize + DropShadowOffsetY) * scale BELOW the text for the shadow;
                // lift the baseline by the same amount so the glyphs stay where they would be without a shadow
                // instead of sinking into the reserved shadow band.
                float shadowOffset = (DropShadowSize > 0 && DropShadowColor != TransparentColor)
                    ? (float)(DropShadowSize * scale + DropShadowOffsetY * scale)
                    : 0f;

                float baselineY = 0;
                float moveToBaseline = 0f;
                float useLineHeight = 0f;

                int totalLines = processLines.Length;
                for (int lineIndex = 0; lineIndex < totalLines; lineIndex++)
                {
                    var line = processLines[lineIndex];

                    // the line box: every line as tall as the tallest one (LineHeightUniform), or as its own fonts;
                    // the baseline at its bottom minus the descent, LineHeight's extra space split above and below
                    float lineHeight, lineDescent;
                    if (LineHeightUniform)
                    {
                        lineHeight = MeasuredLineHeight;
                        lineDescent = FontMetrics.Descent;
                    }
                    else
                    {
                        lineHeight = line.Height;
                        lineDescent = line.Descent;
                    }

                    var add = lineHeight - lineHeight / LineHeight;
                    var move = lineHeight - add / 2.0;
                    var lineMoveToBaseline = (float)(move - lineDescent - strokeOffset - shadowOffset);

                    if (lineNb == 0)
                    {
                        baselineY = rectDraw.Top + lineMoveToBaseline;
                        float diff = (float)(rectDraw.Height - ContentSize.Pixels.Height);
                        if (VerticalTextAlignment == TextAlignment.End && diff > 0)
                        {
                            baselineY += diff;
                        }
                        else if (VerticalTextAlignment == TextAlignment.Center && diff > 0)
                        {
                            baselineY += diff / 2f;
                        }
                    }
                    else
                    {
                        // the previous line moved baselineY by its own height and spacing: from its baseline to this line's
                        // top plus its own baseline offset
                        baselineY += lineMoveToBaseline - moveToBaseline;
                    }

                    moveToBaseline = lineMoveToBaseline;
                    useLineHeight = lineHeight;

                    lineNb++;

                    if (line.IsNewParagraph && lineNb > 1)
                    {
                        baselineY += (float)SpaceBetweenParagraphs;
                    }

                    float alignedLineDrawingStartX = rectDraw.Left + strokeOffset;
                    if (lineNb == 1)
                    {
                        alignedLineDrawingStartX += startOffset.X;
                    }

                    float enlargeSpaceCharacter = 0.0f;
                    float fillCharactersOffset = 0.0f;

                    // Use ViewportConstraintWidth when the draw rect is scroll-unconstrained (huge).
                    var alignWidth = rectDraw.Width < MaxRealPixelSize ? rectDraw.Width
                        : ViewportConstraintWidth > 0 ? ViewportConstraintWidth : 0f;

                    // Start and End follow the paragraph's direction: a right-to-left paragraph starts at the right edge,
                    // and the line Fill does not stretch (its last one) sits there too
                    var alignment = HorizontalTextAlignment;
                    if (line.IsRightToLeft && line.Carets != null)
                    {
                        if (alignment == DrawTextAlignment.Start
                            || (alignment == DrawTextAlignment.FillWords || alignment == DrawTextAlignment.FillCharacters)
                            && line.IsLastInParagraph)
                            alignment = DrawTextAlignment.End;
                        else if (alignment == DrawTextAlignment.End)
                            alignment = DrawTextAlignment.Start;
                    }

                    if (alignment == DrawTextAlignment.Center && alignWidth > 0)
                    {
                        alignedLineDrawingStartX += (alignWidth - line.Width) / 2.0f;
                    }
                    else if (alignment == DrawTextAlignment.End && alignWidth > 0)
                    {
                        alignedLineDrawingStartX += alignWidth - line.Width;
                    }
                    else if (alignWidth > 0 &&
                             ((alignment == DrawTextAlignment.FillWords
                              || alignment == DrawTextAlignment.FillCharacters) && !line.IsLastInParagraph
                             || alignment == DrawTextAlignment.FillWordsFull
                             || alignment == DrawTextAlignment.FillCharactersFull))
                    {
                        float emptySpace = alignWidth - line.Width;
                        if (lineNb == 1)
                        {
                            emptySpace = alignWidth - (line.Width + startOffset.X);
                        }

                        if (emptySpace > 0)
                        {
                            if (HorizontalTextAlignment == DrawTextAlignment.FillWords
                                || HorizontalTextAlignment == DrawTextAlignment.FillWordsFull)
                            {
                                var valSpan = line.Value.AsSpan();
                                int spaceCount = 0;
                                for (int si = 0; si < valSpan.Length; si++)
                                {
                                    if (valSpan[si] == SpaceChar) spaceCount++;
                                }

                                if (spaceCount > 0)
                                {
                                    enlargeSpaceCharacter = emptySpace / spaceCount;
                                }
                            }
                            else if (HorizontalTextAlignment == DrawTextAlignment.FillCharacters
                                     || HorizontalTextAlignment == DrawTextAlignment.FillCharactersFull)
                            {
                                if (line.Value.Length > 1)
                                {
                                    fillCharactersOffset = emptySpace / (line.Value.Length - 1);
                                }
                            }
                        }
                    }

                    // a line wider than the label starts where its paragraph starts, whatever the alignment: the left
                    // edge, the right edge for a right-to-left paragraph; it is cut at its end
                    if (line.IsRightToLeft && line.Carets != null && alignWidth > 0 && line.Width > alignWidth)
                        alignedLineDrawingStartX = rectDraw.Left + strokeOffset + alignWidth - line.Width;
                    else if (alignedLineDrawingStartX < rectDraw.Left)
                        alignedLineDrawingStartX = rectDraw.Left;

                    line.Bounds = new SKRect(
                        alignedLineDrawingStartX,
                        baselineY - moveToBaseline,
                        alignedLineDrawingStartX + line.Width,
                        baselineY - moveToBaseline + useLineHeight);

                    if (GradientByLines)
                    {
                        SetupGradient(paintDefault, TextFillGradient, line.Bounds);
                        if (paintStroke != null)
                        {
                            SetupGradient(paintStroke, StrokeGradient, line.Bounds);
                        }
                    }

                    float offsetX = 0;
                    int spanCount = line.Spans.Count;

                    for (int spanIndex = 0; spanIndex < spanCount; spanIndex++)
                    {
                        var lineSpan = line.Spans[spanIndex];
                        var paint = paintDefault;
                        var font = fontDefault;
                        SKRect rectPrecalculatedSpanBounds = SKRect.Empty;

                        //special span deco, might come from SkiaRichLabel
                        if (lineSpan.Span != null)
                        {
                            paint = lineSpan.Span.SetupPaint(scale, paintDefault, fontDefault);
                            font = lineSpan.Span.Font;

                            //first span can initiate painting line background
                            if (spanIndex == 0 && lineSpan.Span.ParagraphColor != Colors.Transparent)
                            {
                                rectPrecalculatedSpanBounds = new SKRect(
                                    alignedLineDrawingStartX,
                                    line.Bounds.Top,
                                    alignedLineDrawingStartX + rectDraw.Width,
                                    line.Bounds.Bottom + (float)SpaceBetweenParagraphs);

                                PaintDeco.Color = lineSpan.Span.ParagraphColor.ToSKColor();
                                PaintDeco.Style = SKPaintStyle.StrokeAndFill;
                                canvas.DrawRect(rectPrecalculatedSpanBounds, PaintDeco);
                            }
                        }

                        float offsetAdjustmentX = 0.0f;

                        if (lineSpan.Span is IDrawnTextSpan drawn)
                        {
                            float drawnX = (float)Math.Round(alignedLineDrawingStartX + offsetX);
                            float drawnY;

                            if (drawn.VerticalAlignement == DrawImageAlignment.Center)
                            {
                                drawnY = (float)Math.Round(line.Bounds.Bottom - lineSpan.Size.Height
                                                                              - (line.Bounds.Height -
                                                                                  lineSpan.Size.Height) / 2f);
                            }
                            else if (drawn.VerticalAlignement == DrawImageAlignment.End)
                            {
                                drawnY = (float)Math.Round(line.Bounds.Bottom - lineSpan.Size.Height);
                            }
                            else
                            {
                                drawnY = (float)Math.Round(line.Bounds.Top);
                            }

                            SKRect drawnDestination = new SKRect(drawnX, drawnY, drawnX + lineSpan.Size.Width,
                                line.Bounds.Bottom);
                            drawn.Render(ctx.WithDestination(drawnDestination));
                        }
                        else if (lineSpan.NeedsShaping)
                        {
                            if (lineSpan.Span != null && lineSpan.Span.BackgroundColor != Colors.Transparent)
                            {
                                // the glyph path below draws it too: a highlighted Arabic or emoji span keeps its highlight
                                float bgBottom = baselineY + lineDescent;
                                rectPrecalculatedSpanBounds = new SKRect(
                                    alignedLineDrawingStartX + offsetX,
                                    bgBottom - lineSpan.Size.Height,
                                    alignedLineDrawingStartX + offsetX + lineSpan.Size.Width,
                                    bgBottom);
                                PaintDeco.Color = lineSpan.Span.BackgroundColor.ToSKColor();
                                PaintDeco.Style = SKPaintStyle.StrokeAndFill;
                                canvas.DrawRect(rectPrecalculatedSpanBounds, PaintDeco);
                            }

                            DrawShapedText(canvas,
                                lineSpan.Text,
                                (float)Math.Round(alignedLineDrawingStartX + offsetX),
                                (float)Math.Round(baselineY),
                                paint, font, lineSpan.ShapeRightToLeft);
                        }
                        else if (lineSpan.Glyphs != null)
                        {
                            var glyphs = lineSpan.Glyphs;
                            int glyphCount = glyphs.Length;

                            // Declare charIndex before the local function
                            int charIndex = 0;

                            float MoveOffsetAdjustmentX(float x, ReadOnlySpan<char> p)
                            {
                                if (p.Length == 1)
                                {
                                    // Adjust only if not first char and we have fillCharactersOffset
                                    if (enlargeSpaceCharacter > 0 && p[0] == SpaceChar)
                                    {
                                        x += enlargeSpaceCharacter;
                                    }
                                    else if (fillCharactersOffset > 0 && charIndex > 0)
                                    {
                                        x += fillCharactersOffset;
                                    }
                                }

                                return x;
                            }

                            // If background color is set, precompute final width
                            if (lineSpan.Span != null && lineSpan.Span.BackgroundColor != Colors.Transparent)
                            {
                                float x = offsetAdjustmentX;
                                for (charIndex = 0; charIndex < glyphCount; charIndex++)
                                {
                                    x = MoveOffsetAdjustmentX(x, glyphs[charIndex].GetGlyphText());
                                }

                                // Reset charIndex after precomputation
                                charIndex = 0;

                                float bgHeight = lineSpan.Size.Height;
                                float bgBottom = baselineY + lineDescent;
                                float bgTop = bgBottom - bgHeight;
                                rectPrecalculatedSpanBounds = new SKRect(
                                    alignedLineDrawingStartX + offsetX,
                                    bgTop,
                                    alignedLineDrawingStartX + offsetX + lineSpan.Size.Width + x,
                                    bgBottom);

                                PaintDeco.Color = lineSpan.Span.BackgroundColor.ToSKColor();
                                PaintDeco.Style = SKPaintStyle.StrokeAndFill;
                                canvas.DrawRect(rectPrecalculatedSpanBounds, PaintDeco);
                            }

                            // Now draw each glyph
                            charIndex = 0;
                            for (; charIndex < glyphCount; charIndex++)
                            {
                                var glyph = glyphs[charIndex];
                                offsetAdjustmentX = MoveOffsetAdjustmentX(offsetAdjustmentX, glyph.GetGlyphText());

                                float posX = alignedLineDrawingStartX + offsetX + glyph.Position + offsetAdjustmentX;

                                DrawCharacter(canvas,
                                    lineNb - 1,
                                    charIndex,
                                    glyph.GetGlyphText(),
                                    posX,
                                    baselineY,
                                    paint, font,
                                    paintStroke, fontStroke,
                                    paintDropShadow, fontDropShadow,
                                    line.Bounds,
                                    (float)scale);
                            }
                        }
                        else
                        {
                            DrawText(canvas,
                                alignedLineDrawingStartX + offsetX,
                                baselineY,
                                line.Value,
                                paintDefault, fontDefault,
                                paintStroke, fontStroke,
                                paintDropShadow, fontDropShadow,
                                (float)scale);
                        }

                        offsetX += lineSpan.Size.Width + offsetAdjustmentX;

                        if (lineSpan.Span != null)
                        {
                            float srHeight = lineSpan.Size.Height;
                            float srBottom = baselineY + lineDescent;
                            float srTop = srBottom - srHeight;
                            var lineSpanRect = new SKRect(
                                alignedLineDrawingStartX + offsetX - (lineSpan.Size.Width + offsetAdjustmentX),
                                srTop,
                                alignedLineDrawingStartX + offsetX,
                                srBottom);

                            lineSpan.Span.Rects.Add(lineSpanRect);
                            SpanPostDraw(canvas, lineSpan.Span, lineSpanRect, baselineY);
                        }
                    }

                    if (MaxLines > 0 && lineNb == MaxLines)
                    {
                        break;
                    }

                    baselineY += (float)(useLineHeight + GetSpaceBetweenLines(useLineHeight));
                }
            }
        }

        /// <summary>
        /// If strokePaint==null will not stroke
        /// </summary>
        /// <param name="canvas"></param>
        /// <param name="x"></param>
        /// <param name="y"></param>
        /// <param name="text"></param>
        /// <param name="textPaint"></param>
        /// <param name="strokePaint"></param>
        /// <param name="scale"></param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void DrawText(SKCanvas canvas, float x, float y, string text,
            SKPaint textPaint, SKFont textFont,
            SKPaint strokePaint, SKFont strokeFont,
            SKPaint paintDropShadow, SKFont fontDropShadow,
            float scale)
        {
            if (paintDropShadow != null)
            {
                var offsetX = (int)(scale * DropShadowOffsetX);
                var offsetY = (int)(scale * DropShadowOffsetY);
                DrawTextInternal(canvas, text, x + offsetX, y + offsetY, paintDropShadow, fontDropShadow, scale);
            }

            if (strokePaint != null)
            {
                DrawTextInternal(canvas, text, x, y, strokePaint, strokeFont, scale);
            }

            DrawTextInternal(canvas, text, x, y, textPaint, textFont, scale);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void DrawText(SKCanvas canvas, float x, float y,
            ReadOnlySpan<char> characters,
            SKPaint textPaint, SKFont textFont,
            SKPaint strokePaint, SKFont strokeFont,
            SKPaint paintDropShadow, SKFont fontDropShadow,
            float scale)
        {
            //SKCanvas.DrawText has no span overload, convert once for up to 3 passes
            DrawText(canvas, x, y, new string(characters), textPaint, textFont, strokePaint, strokeFont, paintDropShadow, fontDropShadow, scale);
        }

        protected virtual void SpanPostDraw(
            SKCanvas canvas,
            TextSpan span,
            SKRect rect,
            float textY)
        {
            if (span.HasDecorations)
            {
                DrawSpanDecorations(canvas,
                    span,
                    rect.Left,
                    rect.Right,
                    textY);
            }

            if (DebugSpans)
            {
                PaintDeco.StrokeWidth = 0;
                PaintDeco.Color = GetRandomColor().WithAlpha(0.5f).ToSKColor();
                PaintDeco.Style = SKPaintStyle.StrokeAndFill;
                canvas.DrawRect(rect, PaintDeco);
            }
        }

        protected void DrawSpanDecorations(
            SKCanvas canvas,
            TextSpan span,
            float xStart, float xEnd, float y)
        {
            PaintDeco.Style = SkiaSharp.SKPaintStyle.Stroke;
            // the color the span's letters are drawn with: its own when set, else the label's
            PaintDeco.Color = span.Paint?.Color ?? span.TextColor.ToSKColor();
            if (span.Underline)
            {
                var moveY = span.Font.Metrics.UnderlinePosition.GetValueOrDefault();
                if (moveY == 0)
                {
                    moveY = span.RenderingScale;
                }

                var yLevel = (float)Math.Round(y + moveY);

                float lineWidth = span.UnderlineWidth > 0
                    ? (float)(span.UnderlineWidth * span.RenderingScale)
                    : (float)(-span.UnderlineWidth);

                PaintDeco.StrokeWidth = lineWidth;

                canvas.DrawLine(xStart, yLevel, xEnd, yLevel, PaintDeco);
            }

            if (span.Strikeout)
            {
                var moveY = span.Font.Metrics.StrikeoutPosition.GetValueOrDefault();
                if (moveY == 0)
                {
                    moveY = -span.Font.Metrics.XHeight / 2f;
                }

                var yLevel = (float)Math.Round(y + moveY);
                PaintDeco.StrokeWidth = (float)(span.StrikeoutWidth * span.RenderingScale);
                PaintDeco.Color = span.StrikeoutColor.ToSKColor();
                canvas.DrawLine(xStart, yLevel, xEnd, yLevel, PaintDeco);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        void DrawShapedText(
            SKCanvas canvas,
            string text,
            float x,
            float y,
            SKPaint paint,
            SKFont font,
            bool rightToLeft = false)
        {
            if (string.IsNullOrEmpty(text) || Shaper == null || paint == null || font == null || font.Typeface == null)
                return;

            SetupShaper(font.Typeface);
            DrawShapedText(canvas, Shaper, text, x, y, paint, font, rightToLeft);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        void DrawShapedText(
            SKCanvas canvas,
            SKShaper shaper,
            string text,
            float x,
            float y,
            SKPaint paint,
            SKFont font,
            bool rightToLeft = false)
        {
            if (string.IsNullOrEmpty(text) || shaper == null || paint == null || font == null || font.Typeface == null)
                return;

            SKShaper.Result result;
            if (rightToLeft)
            {
                using var buffer = new HarfBuzzSharp.Buffer();
                buffer.AddUtf8(text);
                buffer.GuessSegmentProperties();
                buffer.Direction = HarfBuzzSharp.Direction.RightToLeft;
                result = shaper.Shape(buffer, x, y, font);
            }
            else
            {
                result = shaper.Shape(text, x, y, font);
            }
            using (SKTextBlobBuilder skTextBlobBuilder = new SKTextBlobBuilder())
            {
                SKPositionedRunBuffer positionedRunBuffer =
                    skTextBlobBuilder.AllocatePositionedRun(font, result.Codepoints.Length);
                Span<ushort> glyphSpan = positionedRunBuffer.Glyphs;
                Span<SKPoint> positionSpan = positionedRunBuffer.Positions;
                for (int index = 0; index < result.Codepoints.Length; ++index)
                {
                    glyphSpan[index] = (ushort)result.Codepoints[index];
                    positionSpan[index] = result.Points[index];
                }

                using (SKTextBlob blob = skTextBlobBuilder.Build())
                {
                    if (blob != null)
                    {
                        var color = FoldTextAlpha(paint);
                        canvas.DrawText(blob, 0, 0, paint);
                        if (_textAlpha < 1f)
                            paint.Color = color;
                    }
                }
            }
        }


        /// <summary>
        /// Overriding this to be able to control either control background is drawn (when background color is set) or gradient can be drawn over text 
        /// </summary>
        /// <param name="paint"></param>
        /// <param name="destination"></param>
        /// <returns></returns>
        protected override bool SetupBackgroundPaint(SKPaint paint, SKRect destination)
        {
            if (paint == null)
                return false;

            var color = this.BackgroundColor;
            var gradient = FillGradient;

            if (Background != null)
            {
                if (Background is SolidColorBrush solid)
                {
                    if (solid.Color != null)
                        color = solid.Color;
                }
                else if (Background is GradientBrush gradientBrush)
                {
                    gradient = SkiaGradient.FromBrush(gradientBrush);
                    if (color == null)
                        color = Colors.Black;
                }
            }
            else
            {
                if (BackgroundColor != null)
                {
                    color = BackgroundColor;
                }
            }

            //if (gradient != null && color == null)
            //{
            //    color = Colors.Black;
            //}

            if (color == null || color.Alpha <= 0) return false;

            paint.Color = color.ToSKColor();
            paint.Style = SKPaintStyle.StrokeAndFill;
            paint.BlendMode = this.FillBlendMode;

            SetupGradient(paint, gradient, destination);

            return true;
        }

        #endregion

        #region MEASURE

        public override ScaledSize OnMeasuring(float widthConstraint, float heightConstraint, float scale)
        {
            if (IsMeasuring || !CanDraw || widthConstraint < 0 || heightConstraint < 0)
            {
                // If measuring in a background context, or control can't draw, or constraints are invalid, return cached
                return MeasuredSize;
            }

            lock (LockSetup) //avid crash if double buffering
            {
                IsMeasuring = true;

                try
                {
                    InitializeDefaultContent();

                    if (NeedSetText)
                    {
                        NeedSetText = false;
                        SetTextInternal();
                    }

                    var request = CreateMeasureRequest(widthConstraint, heightConstraint, scale);
                    if (AvoidRemeasuring(request))
                    {
                        return MeasuredSize;
                    }

                    ReplaceFont();
                    if (TypeFace == null)
                        return MeasuredSize; // Unexpected  

                    SetupDefaultPaint(scale);
                    var constraints = GetMeasuringConstraints(request);

                    // Lines laid out on an unbounded width fit any width at least as wide: nothing changed since, so
                    // the same lines come out and only the size adapts to the new constraint (a stack measures a Fill
                    // label for its content first, then at its final width).
                    if (_linesFromUnboundedWidth && !NeedMeasure && !GliphsInvalidated && Lines != null
                        && scale == _linesUnboundedScale
                        && (constraints.Content.Height.Equals(_linesUnboundedHeight)
                            || constraints.Content.Height >= ContentSize.Pixels.Height + LineHeightWithSpacing)
                        && constraints.Content.Width >= ContentSize.Pixels.Width)
                    {
                        return SetMeasuredAdaptToContentSize(constraints, scale);
                    }

                    float textWidthPixels = 0f;
                    float textHeightPixels = 0f;

                    UpdateFontMetrics(PaintDefault, FontDefault);

                    if (Spans.Count == 0
                        && (GliphsInvalidated || _fallbackRuns != null && _fallbackRunsCharacter != FallbackCharacter))
                    {
                        if (GliphsInvalidated)
                            Glyphs = GetGlyphs(TextInternal, FontDefault.Typeface);
                        BuildFallbackRuns();
                    }

                    var layoutSpans = Spans.Count > 0 ? (IList<TextSpan>)Spans : _fallbackRuns;

                    if (layoutSpans == null)
                    {
                        bool needsShaping = false;
                        string text = null;

                        if (AutoFont && Glyphs != null && Glyphs.Count > 0)
                        {
                            var first = Glyphs[0].Symbol;
                            SKTypeface matchedFace = null;
                            foreach (var fallback in TypeFaceFallbacks)
                            {
                                if (GetGlyphs(char.ConvertFromUtf32(first), fallback).First().IsAvailable)
                                {
                                    matchedFace = fallback;
                                    break;
                                }
                            }
                            matchedFace ??= SkiaFontManager.MatchCharacter(first);
                            if (matchedFace != null)
                            {
                                needsShaping = SkiaLabel.UnicodeNeedsShaping(first);
                                TypeFace = matchedFace;
                                FontDefault.Typeface = matchedFace;
                                _fontDefaultTypeface = matchedFace;
                            }

                            text = TextInternal;
                        }
                        else if (Glyphs.Count > 0)
                        {
                            // Replace unprintable symbols with fallback using pooled StringBuilder
                            using var pooledSb = PooledStringBuilder.Get();
                            var sb = pooledSb.StringBuilder;
                            sb.EnsureCapacity(Glyphs.Count); // Pre-allocate capacity
                            for (int i = 0; i < Glyphs.Count; i++)
                            {
                                if (Glyphs[i].IsAvailable)
                                {
                                    SpanMeasurement.AppendSpan(sb, Glyphs[i].GetGlyphText());
                                }
                                else
                                {
                                    SpanMeasurement.AppendChar(sb, FallbackCharacter);
                                }
                            }

                            text = sb.ToString();
                        }
                        else
                        {
                            text = TextInternal;
                        }

                        // shaping comes from the text, not only from AutoFont's first glyph: Arabic or Hebrew in a font
                        // that has their glyphs was drawn unjoined and reversed
                        if (!needsShaping && text != null)
                            needsShaping = TextNeedsShaping(text);

                        Lines = SplitLines(text,
                            PaintDefault,
                            FontDefault,
                            SKPoint.Empty,
                            (float)constraints.Content.Width,
                            (float)constraints.Content.Height,
                            MaxLines,
                            needsShaping,
                            null, scale);
                    }
                    else
                    {
                        // Measure multiple spans
                        // Use pooled list to avoid allocation
                        using var pooledMergedLines = PooledTextLineList.Get();
                        var mergedLines = pooledMergedLines.List;
                        SKPoint offset = SKPoint.Empty;
                        TextLine previousSpanLastLine = null;

                        // Instead of Spans.ToList(), iterate directly:
                        for (int i = 0; i < layoutSpans.Count; i++)
                        {
                            var span = layoutSpans[i];
                            if (string.IsNullOrEmpty(span.Text))
                                continue;

                            span.DrawingOffset = offset;

                            if (!(span is IDrawnTextSpan))
                            {
                                // Only check glyph rendering if not drawn (since drawn might not need shaping).
                                // Before SetupPaint: AutoFindFont picks the span's typeface here, and the font must
                                // measure with it now, not from the next measure on (an emoji run measured with the
                                // text font was drawn wider than its slot, over the text after it)
                                span.CheckGlyphsCanBeRendered();
                            }

                            var paint = span.SetupPaint(scale, PaintDefault, FontDefault);
                            var font = span.Font;

                            _anotherSpanFollows = false;
                            for (int next = i + 1; next < layoutSpans.Count && !_anotherSpanFollows; next++)
                                _anotherSpanFollows = !string.IsNullOrEmpty(layoutSpans[next].Text);

                            var lines = SplitLines(span.TextFiltered,
                                paint,
                                font,
                                offset,
                                constraints.Content.Width,
                                constraints.Content.Height,
                                MaxLines,
                                span.NeedShape,
                                span, scale);

                            if (lines != null && lines.Length > 0)
                            {
                                // Instead of lines.First()/Last(), access directly:
                                var firstLine = lines[0];
                                var lastLine = lines[lines.Length - 1];

                                // merge first one
                                if (previousSpanLastLine != null && mergedLines.Count > 0)
                                {
                                    // Remove last line from merged and merge with firstLine
                                    var lastIndex = mergedLines.Count - 1;
                                    if (mergedLines[lastIndex] == previousSpanLastLine)
                                    {
                                        mergedLines.RemoveAt(lastIndex);
                                    }

                                    MergeSpansForLines(span, firstLine, previousSpanLastLine);
                                }

                                previousSpanLastLine = lastLine;
                                offset = new SKPoint(lastLine.Width - EffectsExtraWidth, 0);

                                // Add all lines from current span
                                mergedLines.AddRange(lines);
                            }
                            else
                            {
                                previousSpanLastLine = null;
                                offset = SKPoint.Empty;
                            }
                        }

                        // Last sanity pass if we don't keep spaces on line breaks
                        int totalLines = mergedLines.Count;
                        if (!KeepSpacesOnLineBreaks && totalLines > 1)
                        {
                            // Avoid LINQ .Count(), use Count property
                            for (int i = 0; i < totalLines - 1; i++) // do not process last line
                            {
                                var line = mergedLines[i];
                                if (line.Value.Length > 0 && line.Value[line.Value.Length - 1] == SpaceChar)
                                {
                                    var span = (line.Spans.Count > 0)
                                        ? line.Spans[line.Spans.Count - 1]
                                        : LineSpan.Default;
                                    if (span.Text != null)
                                    {
                                        // remove last character
                                        span.Text = span.Text.Substring(0, span.Text.Length - 1);
                                        line.Value = line.Value.Substring(0, line.Value.Length - 1);

                                        if (span.Glyphs != null && span.Glyphs.Length > 0)
                                        {
                                            var newArray = span.Glyphs;
                                            if (line.Value.Length > 0)
                                            {
                                                // kill last glyph
                                                float removedPos = span.Glyphs[^1].Position;
                                                line.Width -= (span.Size.Width - removedPos);
                                                Array.Resize(ref newArray, newArray.Length - 1);
                                            }

                                            span.Glyphs = newArray;
                                        }
                                    }
                                }
                            }
                        }

                        if (MaxLines > 0)
                        {
                            Lines = mergedLines.Take(MaxLines).ToArray();
                        }
                        else
                        {
                            Lines = mergedLines.ToArray();
                        }
                    }

                    ApplyBidiToLines(Lines, scale);
                    AddItalicOverhangAtLineEnds(Lines, (float)constraints.Content.Width);
                    UpdateInkOverhang(Lines);

                    GliphsInvalidated = false;

                    if (Lines != null && Lines.Length > 0)
                    {
                        LinesCount = Lines.Length;

                        // Instead of multiple LINQ calls, do one pass:
                        int paragraphCount = 0;
                        float maxLineWidth = 0f;
                        float maxLineHeight = 0f;

                        for (int i = 0; i < Lines.Length; i++)
                        {
                            var line = Lines[i];
                            if (line.IsNewParagraph)
                                paragraphCount++;

                            if (line.Width > maxLineWidth)
                                maxLineWidth = line.Width;

                            if (line.Height > maxLineHeight)
                                maxLineHeight = line.Height;
                        }

                        int addParagraphSpacingsCount = paragraphCount - 1;
                        var addParagraphSpacings = addParagraphSpacingsCount * SpaceBetweenParagraphs;

                        textWidthPixels = maxLineWidth;

                        // Ensure LineHeightPixels is the minimum line height
                        float usedLineHeight =
                            (LineHeightPixels > maxLineHeight) ? LineHeightPixels : maxLineHeight;
                        MeasuredLineHeight = usedLineHeight;
                        if (LineHeightUniform)
                        {
                            textHeightPixels = (float)(usedLineHeight * LinesCount
                                                       + (LinesCount - 1) * GetSpaceBetweenLines(usedLineHeight) +
                                                       addParagraphSpacings);
                        }
                        else
                        {
                            textHeightPixels = GetLinesHeightPixels(LinesCount);
                        }

                        ContentSize = ScaledSize.FromPixels(textWidthPixels, textHeightPixels, scale);
                    }
                    else
                    {
                        // No lines
                        ContentSize = ScaledSize.CreateEmpty(scale);
                        LinesCount = 0;
                    }

                    _linesFromUnboundedWidth = float.IsPositiveInfinity(constraints.Content.Width)
                                               && AutoSize == AutoSizeType.None;
                    _linesUnboundedScale = scale;
                    _linesUnboundedHeight = constraints.Content.Height;

                    return SetMeasuredAdaptToContentSize(constraints, scale);
                }
                finally
                {
                    IsMeasuring = false;
                    NeedMeasure = false;
                }
            }
        }


        /// <summary>
        /// Optimized version of LastNonSpaceIndex that works with spans
        /// </summary>
        public static int LastNonSpaceIndexOptimized(ReadOnlySpan<char> textSpan)
        {
            return SpanMeasurement.LastNonSpaceIndexSpan(textSpan);
        }

        // Word widths per font object and size, looked up by the word as a span of the text: a probe of a line allocates
        // nothing for words already measured (no key string per word, no font name or style read per call).
        private Dictionary<(SKTypeface Typeface, float Size), Dictionary<string, float>>? _wordCache;
        private (SKTypeface Typeface, float Size) _wordCacheKey;
        private Dictionary<string, float>? _wordWidths;

        private bool IsComplexMeasuring =>
            Spans.Count > 0 || _fallbackRuns != null ||
            CharacterSpacing != 1f ||
            HorizontalTextAlignment == DrawTextAlignment.FillWordsFull ||
            HorizontalTextAlignment == DrawTextAlignment.FillCharactersFull ||
            HorizontalTextAlignment == DrawTextAlignment.FillWords ||
            HorizontalTextAlignment == DrawTextAlignment.FillCharacters;

        // Probe: width-only, glyphs discarded. Overrides the O(n²) accumulating-string loop with
        // per-word caching. Committed-line calls go to MeasureLineGlyphs (accurate glyphs, full kern).
        protected virtual (float Width, LineGlyph[] Glyphs) MeasureLineGlyphsProbe(SKPaint paint, SKFont font, string text, bool needsShaping,
            float scale)
        {
            if (needsShaping || charMonoWidthPixels > 0 || IsComplexMeasuring)
                return MeasureLineGlyphs(paint, font, text, needsShaping, scale);

            if (string.IsNullOrEmpty(text))
                return (0f, null);

            var typeface = font.Typeface ?? SkiaFontManager.DefaultTypeface;
            var textSize = font.Size;
            var fontKey = (typeface, textSize);
            if (_wordWidths == null || !_wordCacheKey.Equals(fontKey))
            {
                _wordCache ??= new();
                if (!_wordCache.TryGetValue(fontKey, out _wordWidths))
                    _wordCache[fontKey] = _wordWidths = new Dictionary<string, float>(StringComparer.Ordinal);
                _wordCacheKey = fontKey;
            }

            var widths = _wordWidths.GetAlternateLookup<ReadOnlySpan<char>>();

            float total = 0f;
            int start = 0;

            while (start < text.Length)
            {
                int spaceIdx = text.IndexOf(' ', start);
                int end = spaceIdx < 0 ? text.Length : spaceIdx;

                if (end > start)
                {
                    var word = text.AsSpan(start, end - start);
                    if (!widths.TryGetValue(word, out var w))
                    {
                        w = MeasureTextWidthWithAdvance(paint, font, word);
                        widths[word] = w;
                    }
                    total += w;
                }

                if (spaceIdx < 0) break;

                if (!widths.TryGetValue(" ", out var sw))
                {
                    sw = MeasureTextWidthWithAdvance(paint, font, " ");
                    widths[" "] = sw;
                }
                total += sw;
                start = spaceIdx + 1;
            }

            if (font.SkewX != 0)
                total += Math.Abs(font.SkewX) * textSize;

            return (total, null);
        }

        /// <summary>
        /// Lines of a paragraph with right-to-left text are drawn in Unicode bidi order (<see cref="Bidi"/>): each line is
        /// split into runs of one embedding level (inside a span, never across two), every run is measured and drawn shaped
        /// in its own direction, and the runs are put in visual order (rule L2). Paragraphs without right-to-left letters
        /// are left as they are, at no cost. Alignment does not follow the paragraph direction, as in the other engines.
        /// </summary>
        protected virtual void ApplyBidiToLines(TextLine[] lines, float scale)
        {
            if (lines == null || lines.Length == 0)
                return;

            var paragraphRtl = false;
            var paragraphHasRtl = false;

            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line == null)
                    continue;

                if (i == 0 || line.IsNewParagraph)
                {
                    // paragraph direction and whether it needs the pass at all, from all its lines;
                    // the paragraph text is put together only when one of its lines has a right-to-left letter
                    paragraphHasRtl = false;
                    paragraphRtl = false;
                    for (int k = i; k < lines.Length && (k == i || lines[k] == null || !lines[k].IsNewParagraph); k++)
                    {
                        if (lines[k]?.Value is { } value && Bidi.HasRightToLeft(value))
                        {
                            paragraphHasRtl = true;
                            break;
                        }
                    }
                    if (paragraphHasRtl)
                    {
                        var sb = new System.Text.StringBuilder();
                        for (int k = i; k < lines.Length && (k == i || lines[k] == null || !lines[k].IsNewParagraph); k++)
                            sb.Append(lines[k]?.Value);
                        paragraphRtl = Bidi.IsRightToLeftParagraph(sb.ToString());
                    }
                }

                if (!paragraphHasRtl || line.Spans == null || line.Spans.Count == 0)
                    continue;

                ReorderLine(line, paragraphRtl, scale);
            }
        }

        void ReorderLine(TextLine line, bool rightToLeft, float scale)
        {
            var text = new System.Text.StringBuilder();
            foreach (var span in line.Spans)
                text.Append(span.Text);
            var levels = Bidi.GetLevels(text.ToString().AsSpan(), rightToLeft);
            byte baseLevel = (byte)(rightToLeft ? 1 : 0);

            var pieces = new List<LineSpan>();
            var pieceLevels = new List<byte>();
            var pieceStarts = new List<int>();
            int pos = 0;
            foreach (var span in line.Spans)
            {
                var spanText = span.Text ?? string.Empty;
                if (span.Span is IDrawnTextSpan || spanText.Length == 0)
                {
                    pieces.Add(span);
                    pieceLevels.Add(spanText.Length > 0 && pos < levels.Length ? levels[pos] : baseLevel);
                    pieceStarts.Add(pos);
                    pos += spanText.Length;
                    continue;
                }

                var paint = PaintDefault;
                var font = FontDefault;
                if (span.Span != null)
                {
                    paint = span.Span.SetupPaint(scale, PaintDefault, FontDefault);
                    font = span.Span.Font;
                }

                int start = 0;
                while (start < spanText.Length)
                {
                    var level = levels[pos + start];
                    int end = start + 1;
                    while (end < spanText.Length && levels[pos + end] == level)
                        end++;

                    var piece = spanText.Substring(start, end - start);
                    // a right-to-left run without a right-to-left letter (a lone bracket) would be shaped left to right
                    var forceRightToLeft = (level & 1) == 1 && !Bidi.HasRightToLeft(piece);
                    var measured = forceRightToLeft
                        ? MeasureShapedRightToLeft(font, piece)
                        : MeasureLineGlyphs(paint, font, piece, true, scale);
                    pieces.Add(new LineSpan
                    {
                        Text = piece,
                        Span = span.Span,
                        NeedsShaping = true, // drawn shaped in its own direction, Latin pieces too
                        ShapeRightToLeft = forceRightToLeft,
                        Glyphs = measured.Glyphs,
                        Size = new SKSize(measured.Width, span.Size.Height),
                    });
                    pieceLevels.Add(level);
                    pieceStarts.Add(pos + start);
                    start = end;
                }

                pos += spanText.Length;
            }

            var order = Bidi.VisualOrder(pieceLevels);
            var carets = new LineCaret[pos];
            line.Spans.Clear();
            float width = 0;
            foreach (var index in order)
            {
                var piece = pieces[index];
                SetPieceCarets(carets, piece, pieceStarts[index], width, (pieceLevels[index] & 1) == 1);
                line.Spans.Add(piece);
                width += piece.Size.Width;
            }
            line.Width = width;
            line.Carets = carets;
            line.IsRightToLeft = rightToLeft;
        }

        /// <summary>
        /// Width and caret glyphs of a run shaped right to left whatever its characters (see
        /// <see cref="LineSpan.ShapeRightToLeft"/>).
        /// </summary>
        (float Width, LineGlyph[] Glyphs) MeasureShapedRightToLeft(SKFont font, string text)
        {
            SetupShaper(font.Typeface ?? SkiaFontManager.DefaultTypeface);
            var result = GetShapedText(Shaper, text, font, out var pens, rightToLeft: true);
            return result == null ? (0f, null) : (result.Width, BuildGlyphsFromShaping(result, text, pens));
        }

        /// <summary>
        /// Fills the caret boxes of one visual run from its shaped glyphs: each cluster's box spans from its glyphs' left
        /// edge to the next cluster's, the first code unit of a cluster gets it, the others sit at its trailing edge
        /// with no advance.
        /// </summary>
        static void SetPieceCarets(LineCaret[] carets, LineSpan piece, int logicalStart, float offsetX, bool rightToLeft)
        {
            var length = piece.Text?.Length ?? 0;
            if (length == 0)
                return;

            void Place(int unit, int units, float left, float right)
            {
                carets[logicalStart + unit] = new LineCaret(offsetX + left, right - left, rightToLeft);
                var trailing = offsetX + (rightToLeft ? left : right);
                for (var k = unit + 1; k < unit + units; k++)
                    carets[logicalStart + k] = new LineCaret(trailing, 0, rightToLeft);
            }

            var glyphs = piece.Glyphs;
            if (glyphs == null || glyphs.Length == 0)
            {
                Place(0, length, 0, piece.Size.Width);
                return;
            }

            // visual groups of one cluster: left = its leftmost glyph pen, right = the next group's left
            var groups = new List<(int Cluster, float Left)>();
            for (var g = 0; g < glyphs.Length; g++)
            {
                if (groups.Count > 0 && groups[^1].Cluster == glyphs[g].StartIndex)
                    groups[^1] = (groups[^1].Cluster, Math.Min(groups[^1].Left, glyphs[g].Position));
                else
                    groups.Add((glyphs[g].StartIndex, glyphs[g].Position));
            }

            var boxes = new Dictionary<int, (float Left, float Right)>();
            var prevRight = 0f;
            for (var k = 0; k < groups.Count; k++)
            {
                var left = Math.Max(groups[k].Left, prevRight);
                var right = Math.Max(left, k + 1 < groups.Count ? groups[k + 1].Left : piece.Size.Width);
                boxes[groups[k].Cluster] = boxes.TryGetValue(groups[k].Cluster, out var had)
                    ? (Math.Min(had.Left, left), Math.Max(had.Right, right))
                    : (left, right);
                prevRight = right;
            }

            // a cluster covers its code units up to the next cluster in text order
            var clusters = boxes.Keys.Where(c => c >= 0 && c < length).OrderBy(c => c).ToList();
            if (clusters.Count == 0 || clusters[0] != 0)
                clusters.Insert(0, 0);
            for (var c = 0; c < clusters.Count; c++)
            {
                var box = boxes.TryGetValue(clusters[c], out var b) ? b : (0f, 0f);
                var next = c + 1 < clusters.Count ? clusters[c + 1] : length;
                Place(clusters[c], next - clusters[c], box.Item1, box.Item2);
            }
        }

        /// <summary>
        /// Synthetic italic slants the glyphs to the right past their advance. That room is added once, at the end of a
        /// line whose last run is italic and ends with ink, so its last letter is not cut at the label's edge. Inside a
        /// line the slant leans over the next run's leading space. Never makes a line wider than the width the label was
        /// given.
        /// </summary>
        protected virtual void AddItalicOverhangAtLineEnds(TextLine[] lines, float maxWidth)
        {
            if (lines == null)
                return;

            foreach (var line in lines)
            {
                if (line?.Spans == null || line.Spans.Count == 0)
                    continue;

                var last = line.Spans[^1];
                var font = last.Span?.Font ?? FontDefault;
                if (font == null || font.SkewX == 0 || string.IsNullOrEmpty(last.Text) || char.IsWhiteSpace(last.Text[^1]))
                    continue;

                var room = Math.Abs(font.SkewX) * font.Size;
                if (maxWidth > 0 && !float.IsInfinity(maxWidth))
                    room = Math.Min(room, Math.Max(0, maxWidth - line.Width));
                if (room <= 0)
                    continue;

                last.Size = new SKSize(last.Size.Width + room, last.Size.Height);
                line.Spans[^1] = last;
                line.Width += room;
            }
        }

        protected virtual (float Width, LineGlyph[] Glyphs) MeasureLineGlyphs(SKPaint paint, SKFont font, string text, bool needsShaping,
            float scale)
        {
            if (string.IsNullOrEmpty(text))
                return (0.0f, null);

            var paintTypeface = font.Typeface ?? SkiaFontManager.DefaultTypeface;

            // Use pooled list to avoid allocation
            using var pooledPositions = PooledLineGlyphList.Get();
            var positions = pooledPositions.List;
            float value = 0.0f;
            float offsetX = 0f;

            if (needsShaping)
            {
                SetupShaper(paintTypeface);
                float[] pens = null;
                var result = NeedsGlyphPositions
                    ? GetShapedText(Shaper, text, font, out pens)
                    : GetShapedText(Shaper, text, 0, 0, paint, font);
                if (result == null)
                {
                    return (0.0f, null);
                }

                var measured = GetResultSize(result);

                // Callers that only need width (normal labels) skip building positioned glyphs.
                // Editors set NeedsGlyphPositions: without positioned glyphs for SHAPED runs
                // (emoji, complex scripts) the caret can't map CursorPosition to an X over them,
                // so the cursor stays stuck (e.g. after inserting "play😉"). Build them here.
                if (!NeedsGlyphPositions)
                {
                    return (measured.Width, null);
                }

                var shapedGlyphs = BuildGlyphsFromShaping(result, text, pens);
                return (measured.Width, shapedGlyphs);
            }

            if (charMonoWidthPixels > 0)
            {
                // glyphs are built only by the branches that position them: a plain line needs its width only
                var glyphs = GetGlyphs(text, paintTypeface);
                foreach (var g in glyphs)
                {
                    if (g.Symbol == 0xFE0F || g.Symbol == 0xFE0E)
                    {
                        positions.Add(LineGlyph.FromGlyph(g, offsetX, 0f));
                        continue;
                    }

                    var print = g.GetGlyphText();
                    var mono = g.IsNumber();
                    var thisWidth = MeasureTextWidthWithAdvance(paint, font, print);
                    var centerOffset = 0f;

                    if (mono)
                    {
                        centerOffset = (charMonoWidthPixels - thisWidth) / 2.0f;
                    }

                    var valueOffset = offsetX + centerOffset;
                    positions.Add(LineGlyph.FromGlyph(g, valueOffset, thisWidth));

                    if (mono)
                    {
                        offsetX += charMonoWidthPixels;
                        value += charMonoWidthPixels;
                    }
                    else
                    {
                        offsetX += thisWidth;
                        value += thisWidth;
                    }
                }

                var arr = positions.ToArray();
                return (value, arr);
            }

            // Check if we need character spacing or alignment adjustments
            bool requiresComplexMeasuring =
                NeedsGlyphPositions ||
                Spans.Count > 0 || _fallbackRuns != null ||
                CharacterSpacing != 1f ||
                HorizontalTextAlignment == DrawTextAlignment.FillWordsFull ||
                HorizontalTextAlignment == DrawTextAlignment.FillCharactersFull ||
                HorizontalTextAlignment == DrawTextAlignment.FillWords ||
                HorizontalTextAlignment == DrawTextAlignment.FillCharacters;

            if (requiresComplexMeasuring)
            {
                var spacingModifier = (float)(scale * (CharacterSpacing - 1));
                var pos = 0;

                // italic slant room is added once at the end of a line (AddItalicOverhangAtLineEnds), not per run
                var glyphs = GetGlyphs(text, paintTypeface);
                foreach (var g in glyphs)
                {
                    // VS16/VS15 variation selectors are zero-width modifiers; some Windows fonts report non-zero advance
                    if (g.Symbol == 0xFE0F || g.Symbol == 0xFE0E)
                    {
                        positions.Add(LineGlyph.FromGlyph(g, offsetX, 0f));
                        pos++;
                        continue;
                    }

                    var thisWidth = SpanMeasurement.MeasureTextWidthWithAdvanceSpan(font, paint, g.GetGlyphText());

                    positions.Add(LineGlyph.FromGlyph(g, offsetX, thisWidth));
                    offsetX += thisWidth + spacingModifier;
                    value += thisWidth + spacingModifier;
                    pos++;
                }


                var finalWidth = value - spacingModifier;
                var arr2 = positions.ToArray();
                return (finalWidth, arr2);
            }

            var simpleValue = MeasureTextWidthWithAdvance(paint, font, text);

            return (simpleValue, null);
        }

        protected virtual DecomposedText DecomposeText(string text, SKPaint paint, SKFont font,
            SKPoint firstLineOffset,
            float maxWidth,
            float maxHeight, //-1
            int maxLines, //-1
            bool needsShaping,
            TextSpan span, float scale)
        {
            var ret = new DecomposedText();
            // Use pooled list to avoid allocation
            using var pooledResult = PooledTextLineList.Get();
            var result = pooledResult.List;

            if (span != null)
            {
                needsShaping = span.NeedShape;

                if (span is IDrawnTextSpan drawn)
                {
                    var drawnMeasured = drawn.Measure(maxWidth, maxHeight, scale);

                    //todo check we fit
                    var fitWidth = maxWidth - firstLineOffset.X;
                    if (drawnMeasured.Pixels.Width > fitWidth)
                    {
                        AddEmptyLine(result, span, null, drawnMeasured.Pixels.Height,
                            firstLineOffset.X == 0, needsShaping);
                    }

                    result.Add(new TextLine()
                    {
                        Width = drawnMeasured.Pixels.Width,
                        Height = Math.Max(drawnMeasured.Pixels.Height, LineHeightPixels),
                        Ascent = -FontMetrics.Ascent,
                        Descent = FontMetrics.Descent,
                        Value = span.TextFiltered,
                        Spans = new()
                        {
                            new LineSpan()
                            {
                                NeedsShaping = needsShaping,
                                Glyphs = Array.Empty<LineGlyph>(),
                                Text = span.TextFiltered,
                                Span = span,
                                Size = drawnMeasured.Pixels
                            }
                        }
                    });

                    ret.Lines = result.ToArray();
                    return ret;
                }
            }

            bool isCut = false;
            float totalHeight = 0;
            var countLines = 0;

            bool offsetFirstLine = false;
            var limitWidth = maxWidth;

            var paragraphs = text.Split('\n');
            ret.CountParagraphs = paragraphs.Length;

            foreach (var paragraph in paragraphs)
            {
                var paragraphLines = paragraph.Split('\u2028');

                for (int paragraphLineIndex = 0; paragraphLineIndex < paragraphLines.Length; paragraphLineIndex++)
                {
                var line = paragraphLines[paragraphLineIndex];
                bool isNewParagraph = paragraphLineIndex == 0 && firstLineOffset.X == 0; // explicit paragraph break only

                countLines++;

                if (!offsetFirstLine)
                {
                    offsetFirstLine = true;
                    limitWidth = maxWidth - firstLineOffset.X;
                }
                else
                {
                    limitWidth = maxWidth;
                }

                if (maxLines > 0 && countLines > maxLines)
                {
                    isCut = true;
                    break;
                }

                var lineIndex = 0;
                var lineResult = "";
                var paragraphStartLineCount = result.Count;
                float width = 0;
                var space = SpaceChar;
                bool spanPostponed = false;
                Stack<string> stackWords;

                if (LineBreakMode == LineBreakMode.NoWrap && maxLines == 1)
                {
                    stackWords = new Stack<string>(new[] { line });
                }
                else
                {
                    stackWords = new Stack<string>(SplitLineToWords(line, space));
                }

                //returns true if need stop processing: was last allowed line
                bool AddLine(string adding, string full = null)
                {
                    bool assingnIsNewParagraph = isNewParagraph;

                    isNewParagraph = false; //have to set again to true upstairs

                    bool retAdd = true;
                    var wasLastChunk = false;
                    var lineLimit = limitWidth; // this line's room: after a previous span on the first line

                    totalHeight += (float)LineHeightWithSpacing;
                    limitWidth = maxWidth; //reset the first line offset

                    if ((maxHeight > -1 && maxHeight < totalHeight + LineHeightWithSpacing)
                        || (maxLines > -1 && maxLines == result.Count + 1))
                    {
                        wasLastChunk = true;
                        retAdd = false;
                    }

                    if (!string.IsNullOrEmpty(adding))
                    {
                        if (wasLastChunk)
                        {
                            if (!string.IsNullOrEmpty(full)) //we didn't fit
                            {
                                if (LineBreakMode == LineBreakMode.TailTruncation)
                                {
                                    var maybeTrail = full + Trail;
                                    var limitText = CutLineToFit(paint, font, maybeTrail, lineLimit, needsShaping, scale);
                                    if (limitText.Limit > 0)
                                    {
                                        adding = maybeTrail.Left(limitText.Limit).TrimEnd() + Trail;
                                        width = limitText.Width;
                                    }
                                    else
                                    {
                                        adding = maybeTrail;
                                        width = limitText.Width;
                                    }
                                }

                                isCut = true;
                            }
                        }

                        var smartMeasure = MeasureLineGlyphs(paint, font, adding, needsShaping, scale);

                        var widthBlock = smartMeasure.Width; // unrounded: the same line widths as the other engines; drawing still snaps to pixels
                        // the span and the label's own font share the baseline: the line takes the larger ascent and
                        // the larger descent, rounded once
                        var spanMetrics = font.Metrics;
                        var lineAscent = Math.Max(-spanMetrics.Ascent, -FontMetrics.Ascent);
                        var lineDescent = Math.Max(spanMetrics.Descent, FontMetrics.Descent);
                        var heightBlock = TextLineHeight(lineAscent, lineDescent);

                        if (StrokeWidth > 0 && StrokeColor != TransparentColor)
                        {
                            float additionalWidth = (float)(StrokeWidth * 2 * RenderingScale);
                            widthBlock += additionalWidth * 2;
                        }

                        if (DropShadowSize > 0 && DropShadowColor != TransparentColor)
                        {
                            float additionalWidth =
                                (float)(DropShadowSize * RenderingScale + DropShadowOffsetX * RenderingScale);
                            widthBlock += additionalWidth;
                        }

                        // the outline and shadow room belongs to the line, once: a span advances by its glyphs, so
                        // the spans of one line (markdown runs, mixed styles) sit as close as the font sets them
                        var chunk = new LineSpan()
                        {
                            NeedsShaping = needsShaping,
                            Glyphs = smartMeasure.Glyphs,
                            Text = adding.Replace("\n", "").Replace("\u2028", ""),
                            Span = span,
                            Size = new(widthBlock - EffectsExtraWidth, heightBlock)
                        };

                        var addLine = new TextLine()
                        {
                            Value = adding,
                            IsNewParagraph = assingnIsNewParagraph,
                            Width = widthBlock,
                            Height = heightBlock,
                            Ascent = lineAscent,
                            Descent = lineDescent,
                            Spans = new() { chunk }
                        };

                        if (result.Count > 0)
                        {
                            result[^1].IsLastInParagraph = addLine.IsNewParagraph;
                        }

                        result.Add(addLine);

                        if (assingnIsNewParagraph && result.Count > 1)
                        {
                            totalHeight += (float)SpaceBetweenParagraphs;
                        }

                        width = 0;
                        lineResult = "";
                    }

                    return retAdd;
                }

                void PostponeToNextLine(string text)
                {
                    stackWords.Push(text);
                    lineResult = "";
                    width = 0;
                }

                // largest index after 'from' where text may break (CJK) and text[..index] still fits, -1 when none fits
                int FitAtBreak(string text, int from, float limit)
                {
                    var breaks = new List<int>();
                    for (var i = from + 1; i < text.Length; i++)
                    {
                        if (CanBreakInsideWord(text, i))
                            breaks.Add(i);
                    }

                    var best = -1;
                    int lo = 0, hi = breaks.Count - 1;
                    while (lo <= hi)
                    {
                        var mid = (lo + hi) / 2;
                        var fitsWidth = MeasureLineGlyphsProbe(paint, font, text.Substring(0, breaks[mid]), needsShaping, scale).Width;
                        if (fitsWidth - limit > 1)
                        {
                            hi = mid - 1;
                        }
                        else
                        {
                            best = breaks[mid];
                            lo = mid + 1;
                        }
                    }

                    return best;
                }

                void AddEmptyLineInternal()
                {
                    totalHeight = AddEmptyLine(result, span, font, totalHeight,
                        isNewParagraph, needsShaping);

                    isNewParagraph = false;
                    width = 0;
                    lineResult = "";
                    limitWidth = maxWidth;
                }

                while (stackWords.Count > 0)
                {
                    var word = stackWords.Pop();

                    if (string.IsNullOrEmpty(word))
                    {
                        if (!string.IsNullOrEmpty(lineResult))
                        {
                            lineResult += " "; // Add one space for each empty string
                        }

                        continue;
                    }

                    // the space after the last word is for a caret at the end of the text, not for the middle of a line
                    // that goes on with the next span
                    if (KeepSpacesOnLineBreaks && lineIndex > 0
                        && !(_anotherSpanFollows && (stackWords.Count == 0 || stackWords.Count == 1 && string.IsNullOrWhiteSpace(stackWords.Peek()))))
                    {
                        word += space;
                    }

                    lineIndex++;

                    var textLine = word;

                    bool severalWords = false;
                    if (width > 0) //got some text from previous pass
                    {
                        if (lineResult.Right(1) == Splitter || word.Left() == Splitter)
                        {
                            textLine = lineResult + word;
                        }
                        else
                        {
                            textLine = lineResult + space + word;
                        }

                        severalWords = true;
                    }

                    var textWidth = MeasureLineGlyphsProbe(paint, font, textLine, needsShaping, scale).Width;

                    //apply

                    width = textWidth;

                    if (width - limitWidth > 1)
                    {
                        //the whole word is bigger than width,

                        //need break word,
                        if (severalWords && LineBreakMode != LineBreakMode.NoWrap)
                        {
                            // Chinese / Japanese have no spaces: the word fills the rest of the line up to its last
                            // break opportunity that fits, the remainder goes to the next line
                            var joined = textLine.Length - word.Length;
                            var fitsJoined = HasCjk(word) ? FitAtBreak(textLine, joined, limitWidth) : -1;
                            if (fitsJoined > joined)
                            {
                                if (!AddLine(textLine.Substring(0, fitsJoined), textLine))
                                {
                                    break; //was last allowed line
                                }

                                PostponeToNextLine(textLine.Substring(fitsJoined));
                                continue;
                            }

                            //cannot add this word
                            if (!AddLine(lineResult, textLine))
                            {
                                break; //was last allowed line
                            }

                            PostponeToNextLine(word); //push word
                            continue;
                        }

                        if (LineBreakMode == LineBreakMode.NoWrap)
                        {
                            //silly add
                            AddLine(textLine);
                            continue;
                        }

                        // a word wider than the line: Chinese / Japanese break at the last opportunity that fits;
                        // other words (a long URL) fall through to the break by characters below, WordWrap
                        // included (CSS overflow-wrap: break-word)
                        var fitsAlone = HasCjk(textLine) ? FitAtBreak(textLine, 0, limitWidth) : -1;
                        if (fitsAlone > 0)
                        {
                            if (!AddLine(textLine.Substring(0, fitsAlone), textLine))
                            {
                                break; //was last allowed line
                            }

                            PostponeToNextLine(textLine.Substring(fitsAlone));
                            continue;
                        }

                        if (result.Count == 0 && !spanPostponed && firstLineOffset.X > 0)
                        {
                            //not fitting new span, just postpone to next line
                            spanPostponed = true;

                            if (lineIndex == maxLines)
                            {
                                AddLine(word, textLine);
                                break;
                            }

                            AddEmptyLineInternal();

                            PostponeToNextLine(word); //push word
                            continue;
                        }

                        var cycle = "";
                        var bounds = new SKRect();
                        var maybeLimit = 0;
                        var savedWidth = 0.0f;
                        int lenInsideWord = 0;
                        int posInsideWord = 0;
                        bool needBreak = false;
                        for (int pos = 0; pos < textLine.Length; pos++)
                        {
                            lenInsideWord++;
                            cycle = textLine.Substring(posInsideWord, lenInsideWord);
                            MeasureText(paint, font, cycle, ref bounds);

                            if (Math.Round(bounds.Width + CharacterSpacingWidth(cycle, needsShaping, scale)) > limitWidth)
                            {
                                //remove one last character to maybe fit?
                                var chunk = textLine.Substring(posInsideWord, lenInsideWord - 1);

                                if (string.IsNullOrEmpty(chunk))
                                {
                                    needBreak = true;
                                    break;
                                }

                                width = MeasureLineGlyphsProbe(paint, font, chunk, needsShaping, scale).Width;

                                var pass = textLine;
                                if (paragraphs.Length > 1)
                                    pass = null;

                                if (maxLines > -1 && maxLines == result.Count + 1) //last allowed line
                                {
                                    isCut = true;
                                    AddLine(chunk, pass);
                                    needBreak = true;
                                    break;
                                }

                                var postpone = AddLine(chunk, pass);

                                if (postpone)
                                {
                                    var cut = textLine.Substring(posInsideWord + lenInsideWord - 1,
                                        textLine.Length - (lenInsideWord - 1));

                                    PostponeToNextLine(cut);
                                }
                                else
                                {
                                    needBreak = true;
                                }

                                break;
                            }
                            else
                            {
                                if (pos == textLine.Length - 1)
                                {
                                    //last character, add everything
                                    AddLine(textLine, null);
                                }
                            }
                        }

                        if (needBreak)
                        {
                            break;
                        }
                    }
                    else
                    {
                        lineResult = textLine;
                    }
                }

                //last line
                if (stackWords.Count == 0) //!string.IsNullOrEmpty(lineResult) &&
                {
                    if (!string.IsNullOrEmpty(lineResult))
                    {
                        AddLine(lineResult);
                    }
                    else if (result.Count == paragraphStartLineCount)
                    {
                        //nothing was emitted for this paragraph, so it is really empty.
                        //otherwise lineResult is empty just because AddLine already consumed it
                        //(word-break/truncation exit) and we must not append a phantom empty line
                        AddEmptyLineInternal();
                    }
                }

                if (isCut) // If the text is cut  break paragraphs loop
                {
                    break;
                }
                }

                if (isCut)
                {
                    break;
                }
            }

            //finished iterating paragraphs

            if (result.Count > 0)
            {
                result[^1].IsLastInParagraph = true;
            }

            ret.WasCut = isCut;
            ret.Lines = result.ToArray();

            if (maxHeight > 0 && !isCut)
            {
                ret.HasMoreVerticalSpace = (float)(maxHeight - (totalHeight + LineHeightWithSpacing));
            }

            if (result.Count > 0)
            {
                ret.HasMoreHorizontalSpace =
                    limitWidth - ret.Lines.Max(x => x.Width); // ret.Lines.Max(x => x.Width) < maxWidth + 0.5;
            }

            return ret;
        }

        // a line never starts with these (closing punctuation, small kana, the long vowel mark): JIS X 4051 kinsoku
        const string NoBreakBefore = "、。，．・：；？！゛゜ヽヾゝゞ々〻ー」』）〕］｝〉》】〗〙〟｠»’”‐゠–〜～ぁぃぅぇぉっゃゅょゎゕゖァィゥェォッャュョヮヵヶㇰㇱㇲㇳㇴㇵㇶㇷㇸㇹㇺㇻㇼㇽㇾㇿ｡｣､･ｰｧｨｩｪｫｬｭｮｯ)]},.!?:;%";

        // a line never ends with these (opening brackets and quotes)
        const string NoBreakAfter = "「『（〔［｛〈《【〖〘〝｟«‘“｢([{";

        /// <summary>
        /// Whether a line may break between <paramref name="text"/>[index - 1] and [index] inside a space-free run:
        /// next to a Chinese or Japanese character (ideographs, kana, CJK punctuation, full-width forms), never before
        /// closing punctuation, small kana or the long vowel mark, never after an opening bracket, never inside a
        /// surrogate pair. Korean keeps breaking at spaces only.
        /// </summary>
        public static bool CanBreakInsideWord(string text, int index)
        {
            if (index <= 0 || index >= text.Length)
                return false;

            var before = text[index - 1];
            var after = text[index];
            if (char.IsHighSurrogate(before) || char.IsLowSurrogate(after))
                return false;

            if (!IsCjkAt(text, index - 1) && !IsCjkAt(text, index))
                return false;

            return NoBreakBefore.IndexOf(after) < 0 && NoBreakAfter.IndexOf(before) < 0;
        }

        /// <summary>True when the text holds a Chinese or Japanese character, so it has break opportunities without spaces.</summary>
        public static bool HasCjk(string text)
        {
            for (var i = 0; i < text.Length; i++)
            {
                if (IsCjkAt(text, i))
                    return true;
            }

            return false;
        }

        static bool IsCjkAt(string text, int i)
        {
            var c = text[i];
            int cp = c;
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                cp = char.ConvertToUtf32(c, text[i + 1]);
            else if (char.IsLowSurrogate(c) && i > 0 && char.IsHighSurrogate(text[i - 1]))
                cp = char.ConvertToUtf32(text[i - 1], c);

            return cp >= 0x3000 && cp <= 0x312F     // CJK punctuation, hiragana, katakana, bopomofo
                   || cp >= 0x3190 && cp <= 0x33FF  // kanbun, strokes, katakana extension, enclosed and compatibility
                   || cp >= 0x3400 && cp <= 0x4DBF  // ideographs extension A
                   || cp >= 0x4E00 && cp <= 0x9FFF  // ideographs
                   || cp >= 0xF900 && cp <= 0xFAFF  // compatibility ideographs
                   || cp >= 0xFF00 && cp <= 0xFFEF  // full-width and half-width forms
                   || cp >= 0x20000 && cp <= 0x3FFFF; // ideographs extensions B and later
        }

        List<string> SplitLineToWords(string line, char space)
        {
            if (line.Length == 1 && line[0] == space)
            {
                return new() { line };
            }

            // runs of the space char at both ends (plain loops: no iterator or char array per line)
            int leading = 0;
            while (leading < line.Length && line[leading] == space)
                leading++;
            int trailing = 0;
            while (trailing < line.Length && line[line.Length - 1 - trailing] == space)
                trailing++;

            // Now trim the line and split by space, without removing empty entries
            var trimmedLine = line.Trim();
            var splitWords = trimmedLine.Split(space);
            Array.Reverse(splitWords);
            var words = new List<string>(splitWords.Length + 2);
            words.AddRange(splitWords);

            // words list is inverted!
            if (leading > 0) words.Add(new string(space, leading));
            if (trailing > 0) words.Insert(0, new string(space, trailing));

            //if (words.Count > 0 && NeedsRTL(words[0]))
            //{
            //    words.Reverse();
            //}

            return words;
        }

        protected virtual TextLine[] SplitLines(string text,
            SKPaint paint,
            SKFont font,
            SKPoint firstLineOffset,
            float maxWidth,
            float maxHeight,
            int maxLines,
            bool needsShaping,
            TextSpan span, float scale)
        {
            if (string.IsNullOrEmpty(text) || font.Typeface == null)
            {
                return null;
            }

            if (span != null)
            {
                needsShaping = span.NeedShape;
            }

            bool needCalc = true;
            DecomposedText decomposedText = null;
            var autosize = this.AutoSize;
            var autoSizeFontStep = 0.1f;
            bool grew = false, shrankAfterGrowing = false;

            if (UsingFontSize > 0 &&
                (AutoSize == AutoSizeType.FitFillHorizontal || AutoSize == AutoSizeType.FitFillVertical))
            {
                font.Size = (float)UsingFontSize; //use from last time
                UpdateFontMetrics(paint, font);
            }

            bool calculatingMask = false;
            var measureText = text;

            if (!string.IsNullOrEmpty(AutoSizeText))
            {
                calculatingMask = true;
                measureText = AutoSizeText;
            }

            while (needCalc)
            {
                decomposedText = DecomposeText(measureText, paint, font, firstLineOffset, maxWidth, maxHeight, maxLines,
                    needsShaping, span, scale);

                if (autosize != AutoSizeType.None && maxWidth > 0 && maxHeight > 0)
                {
                    // fit the width: every paragraph on one line, nothing cut, and no line wider than the box
                    // (NoWrap keeps an overflowing line whole, so the line count alone never saw it).
                    // 1px tolerance, same as the word wrap.
                    if ((AutoSize == AutoSizeType.FitHorizontal || AutoSize == AutoSizeType.FitFillHorizontal)
                        && (decomposedText.CountParagraphs != decomposedText.Lines.Length || decomposedText.WasCut
                            || decomposedText.HasMoreHorizontalSpace < -1))
                    {
                        autosize = AutoSizeType.FitHorizontal;
                    }
                    else if ((AutoSize == AutoSizeType.FitVertical || AutoSize == AutoSizeType.FitFillVertical)
                             && decomposedText.WasCut)
                    {
                        autosize = AutoSizeType.FitVertical;
                    }
                    // Fill grows the font only toward a finite size: an unbounded axis always has room.
                    else if ((AutoSize == AutoSizeType.FillVertical || AutoSize == AutoSizeType.FitFillVertical)
                             && float.IsFinite(maxHeight) && decomposedText.HasMoreVerticalSpace >= 3)
                    {
                        autosize = AutoSizeType.FillVertical;
                    }
                    else if ((AutoSize == AutoSizeType.FillHorizontal || AutoSize == AutoSizeType.FitFillHorizontal)
                             && float.IsFinite(maxWidth) && decomposedText.HasMoreHorizontalSpace >= 3)
                    {
                        autosize = AutoSizeType.FillHorizontal;
                    }
                    else
                    {
                        autosize = AutoSizeType.None;
                    }

                    // FitFill modes: once the font had to shrink back after growing, the size that fits is final.
                    // Growing again alternated forever when growing made the text wrap past MaxLines (cut, shrink,
                    // room again, grow...), holding the label lock that every label shares.
                    if (shrankAfterGrowing && (autosize == AutoSizeType.FillVertical || autosize == AutoSizeType.FillHorizontal))
                    {
                        autosize = AutoSizeType.None;
                    }

                    if (autosize == AutoSizeType.FitVertical || autosize == AutoSizeType.FitHorizontal)
                    {
                        shrankAfterGrowing |= grew;
                        if (font.Size == 0)
                        {
                            //wtf just happened
                            Trace.WriteLine(
                                $"[SkiaLabel] Error couldn't fit text '{this.Text}' inside label width {this.Width}");
                            if (Debugger.IsAttached)
                                Debugger.Break();
                            font.Size = 12;
                            needCalc = false;
                        }

                        font.Size -= autoSizeFontStep;
                        UpdateFontMetrics(PaintDefault, FontDefault);
                    }
                    else if (autosize == AutoSizeType.FillVertical || autosize == AutoSizeType.FillHorizontal)
                    {
                        grew = true;
                        font.Size += autoSizeFontStep;
                        UpdateFontMetrics(PaintDefault, FontDefault);
                    }
                }
                else
                {
                    needCalc = false;
                    if (calculatingMask)
                    {
                        calculatingMask = false;
                        measureText = text;
                        decomposedText = DecomposeText(measureText, paint, font, firstLineOffset, maxWidth, maxHeight,
                            maxLines, needsShaping, span, scale);
                    }
                }

                decomposedText.AutoSize = autosize;

                if (_lastDecomposed != null && autosize == AutoSizeType.None) //autosize ended
                {
                    if (_lastDecomposed.AutoSize == AutoSizeType.FillHorizontal)
                    {
                        decomposedText = _lastDecomposed;
                    }
                    else if (_lastDecomposed.AutoSize == AutoSizeType.FitHorizontal)
                    {
                        //var stop = _lastDecomposed.Lines;
                    }
                }

                _lastDecomposed = decomposedText;
            }

            IsCut = decomposedText.WasCut;
            UsingFontSize = font.Size;

            if (ReferenceEquals(font, FontDefault))
            {
                // AutoSize resizes FontDefault behind the SetupDefaultPaint guard: record the real size so the
                // next measure resets it to FontSize. Without this the Fit and Fill modes started from their last
                // size, so FitHorizontal never grew back for a shorter text or a wider box (FitFill modes restart
                // from UsingFontSize on purpose and are not affected).
                _fontDefaultSize = (float)UsingFontSize;
            }

            return decomposedText.Lines;
        }


        /// <summary>The width the outline (StrokeWidth) and the drop shadow add to a line, in pixels.</summary>
        float EffectsExtraWidth
        {
            get
            {
                var extra = 0f;
                if (StrokeWidth > 0 && StrokeColor != TransparentColor)
                    extra += (float)(StrokeWidth * 2 * RenderingScale) * 2;
                if (DropShadowSize > 0 && DropShadowColor != TransparentColor)
                    extra += (float)(DropShadowSize * RenderingScale + DropShadowOffsetX * RenderingScale);
                return extra;
            }
        }

        /// <summary>
        /// A text line's height in pixels from the largest ascent and descent of its fonts: times LineHeight, rounded
        /// once, plus the outline and shadow room.
        /// </summary>
        float TextLineHeight(float ascent, float descent)
        {
            var height = (float)Math.Round((ascent + descent) * LineHeight);
            if (StrokeWidth > 0 && StrokeColor != TransparentColor)
                height += (float)(StrokeWidth * 2 * RenderingScale) * 2;
            if (DropShadowSize > 0 && DropShadowColor != TransparentColor)
                height += (float)(DropShadowSize * RenderingScale + DropShadowOffsetY * RenderingScale);
            return height;
        }

        /// <summary>The span being split has text of another span after it.</summary>
        private bool _anotherSpanFollows;

        public void MergeSpansForLines(
                TextSpan span,
                TextLine line,
                TextLine previousSpanLastLine)
        //merge first line with last from previous span
        {
            if (string.IsNullOrEmpty(previousSpanLastLine.Value))
            {
                return;
            }

            var spans = previousSpanLastLine.Spans.ToList();
            if (!string.IsNullOrEmpty(line.Value))
            {
                spans.AddRange(line.Spans);
                line.Width += previousSpanLastLine.Width - EffectsExtraWidth; // the outline and shadow room once per line
            }
            else
            {
                line.Width = previousSpanLastLine.Width;
            }

            // the spans share one baseline: the larger ascent and the larger descent, rounded once (a drawn span keeps
            // its own height)
            line.Ascent = Math.Max(line.Ascent, previousSpanLastLine.Ascent);
            line.Descent = Math.Max(line.Descent, previousSpanLastLine.Descent);
            line.Height = Math.Max(Math.Max(line.Height, previousSpanLastLine.Height),
                TextLineHeight(line.Ascent, line.Descent));

            line.Spans = spans;

            line.Value = previousSpanLastLine.Value + line.Value;

            line.IsNewParagraph = previousSpanLastLine.IsNewParagraph;
            // var lastSpan = previousSpanLastLine.ApplySpans.LastOrDefault();

            /*
            if (string.IsNullOrEmpty(line.Value))
            {
                line.Value = previousSpanLastLine.Value;
                line.ApplySpans.AddRange(previousSpanLastLine.ApplySpans);
                line.Glyphs = previousSpanLastLine.Glyphs;
                line.Width = previousSpanLastLine.Width;
            }
            else
            {
                line.Value = previousSpanLastLine.Value + line.Value;
                line.ApplySpans.AddRange(previousSpanLastLine.ApplySpans);
                line.ApplySpans.Add(ApplySpan.Create(span,
                    lastSpan.End + 1,
                    lastSpan.End + line.Glyphs.Length));

                // Use pooled list to avoid allocation
                using var pooledCharacterPositions = PooledLineGlyphList.Get();
                var characterPositions = pooledCharacterPositions.List;
                characterPositions.AddRange(previousSpanLastLine.Glyphs);
                var startAt = previousSpanLastLine.Width;
                foreach (var glyph in line.Glyphs)
                {
                    characterPositions.Add(LineGlyph.Move(glyph, glyph.Position + startAt));
                }
                line.Glyphs = characterPositions.ToArray();

                line.Width += previousSpanLastLine.Width;
            }
            */
        }

        /// <summary>
        /// Finds how many characters of <paramref name="textIn"/> fit in <paramref name="maxWidth"/> pixels with the
        /// truncation trail. Pass <paramref name="needsShaping"/> and <paramref name="scale"/> as the line is measured
        /// with, so CharacterSpacing counts as drawn; scale 0 measures without it.
        /// </summary>
        public virtual (int Limit, float Width) CutLineToFit(
            SKPaint paint,
            SKFont font,
            string textIn, float maxWidth, bool needsShaping = false, float scale = 0f)
        {
            SKRect bounds = new SKRect();
            var cycle = "";
            var limit = 0;
            float resultWidth = 0;

            var tail = string.Empty;
            if (LineBreakMode == LineBreakMode.TailTruncation)
                tail = Trail;

            textIn += tail;

            MeasureText(paint, font, textIn, ref bounds);

            if (bounds.Width + CharacterSpacingWidth(textIn, needsShaping, scale) > maxWidth && !string.IsNullOrEmpty(textIn))
            {
                for (int pos = 0; pos < textIn.Length; pos++)
                {
                    cycle = textIn.Left(pos + 1).TrimEnd() + tail;
                    MeasureText(paint, font, cycle, ref bounds);
                    var cycleWidth = bounds.Width + CharacterSpacingWidth(cycle, needsShaping, scale);
                    if (cycleWidth > maxWidth)
                        break;
                    resultWidth = cycleWidth;
                    limit = pos + 1;
                }
            }

            return (limit, resultWidth);
        }

        /// <summary>
        /// Width CharacterSpacing adds to a run of text, as MeasureLineGlyphs lays it out: the gap after every glyph
        /// but the last. Zero where glyphs are drawn without it (shaped text, MonoForDigits) and for scale 0.
        /// </summary>
        float CharacterSpacingWidth(string text, bool needsShaping, float scale)
        {
            if (CharacterSpacing == 1f || scale == 0f || needsShaping || charMonoWidthPixels > 0 || string.IsNullOrEmpty(text))
                return 0f;

            var glyphs = 0;
            foreach (var rune in text.EnumerateRunes())
            {
                if (rune.Value != 0xFE0F && rune.Value != 0xFE0E) // variation selectors get no gap
                    glyphs++;
            }

            return glyphs > 1 ? (glyphs - 1) * (float)(scale * (CharacterSpacing - 1)) : 0f;
        }


        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float MeasureTextWidthWithAdvance(SKPaint paint, SKFont font, string text)
        {
            var bounds = font.MeasureText(text, paint);
            return bounds;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float MeasureTextWidthWithAdvance(SKPaint paint, SKFont font, ReadOnlySpan<char> textSpan)
        {
            var bounds = font.MeasureText(textSpan, paint);

            return bounds;
        }

        /// <summary>
        /// Returns text taken size in pixels. Accounts paint transforms like skew etc.
        /// </summary>
        /// <param name="paint"></param>
        /// <param name="font"></param>
        /// <param name="text"></param>
        /// <param name="bounds"></param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void MeasureText(SKPaint paint, SKFont font, string text, ref SKRect bounds)
        {
            font.MeasureText(text.AsSpan(), out bounds, paint);

            if (font.SkewX != 0)
            {
                float additionalWidth = Math.Abs(font.SkewX) * font.Size;
                bounds.Right += additionalWidth; //notice passed by ref struct will be modified
            }

            if (StrokeWidth > 0 && StrokeColor != TransparentColor)
            {
                float additionalWidth = (float)(StrokeWidth * 2 * RenderingScale);
                bounds.Right += additionalWidth;
                bounds.Left -= additionalWidth;
                bounds.Top -= additionalWidth;
                bounds.Bottom += additionalWidth;
            }

            if (DropShadowSize > 0 && DropShadowColor != TransparentColor)
            {
                float additionalWidth = (float)(DropShadowSize * RenderingScale + DropShadowOffsetX * RenderingScale);
                bounds.Right += additionalWidth;
                float additionalHeight = (float)(DropShadowSize * RenderingScale + DropShadowOffsetY * RenderingScale);
                bounds.Bottom += additionalHeight;
            }

            bounds = new SKRect(
                (float)Math.Floor(bounds.Left),
                (float)Math.Floor(bounds.Top),
                (float)Math.Ceiling(bounds.Right),
                (float)Math.Ceiling(bounds.Bottom)
            );
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int LastNonSpaceIndex(string text)
        {
            for (int i = text.Length - 1; i >= 0; i--)
            {
                if (!char.IsWhiteSpace(text[i]))
                {
                    return i;
                }
            }

            return -1;
        }


        public static List<bool> AreAllGlyphsAvailable(string text, SKTypeface typeface)
        {
            var glyphIds = typeface.GetGlyphs(text);
            var results = new List<bool>(glyphIds.Length); // Use the length of glyphIds instead

            int glyphIndex = 0;
            for (int i = 0; i < text.Length; i++)
            {
                //int codePoint = char.ConvertToUtf32(text, i);

                // Check if it's a high surrogate and increment to skip the low surrogate.
                if (char.IsHighSurrogate(text[i]))
                {
                    i++;
                }

                bool glyphExists = glyphIds[glyphIndex] != 0;
                results.Add(glyphExists);

                // Since each code point maps to a single glyph, increment the glyph index separately.
                glyphIndex++;
            }

            return results;
        }

        /// <summary>
        /// Builds positioned <see cref="LineGlyph"/>s from a shaper result so the caret can map
        /// text positions to X over shaped runs (emoji, ligatures, complex scripts). Each shaped
        /// glyph carries its source cluster (StartIndex/Length in code units) and X position;
        /// a glyph covering N code units (surrogate-pair emoji) is later expanded per code unit
        /// by the editor's GetLineGlyphs.
        /// </summary>
        protected LineGlyph[] BuildGlyphsFromShaping(SKShaper.Result result, string text, float[] pens = null)
        {
            var count = result.Codepoints.Length;
            if (count == 0)
                return Array.Empty<LineGlyph>();

            var glyphs = new LineGlyph[count];
            for (int i = 0; i < count; i++)
            {
                // SKShaper feeds HarfBuzz UTF-8, so Clusters are UTF-8 BYTE offsets — but the caret
                // (CursorPosition, StartIndex/Length) works in UTF-16 code units. Convert. Not doing
                // this made an all-emoji string report wrong lengths (first glyph spanning both emojis)
                // → caret landed at half the typed emojis. ASCII+trailing-emoji happened to mask it.
                int startByte = (int)result.Clusters[i];
                int nextByte = i + 1 < count ? (int)result.Clusters[i + 1] : -1;

                int start = Utf8ByteOffsetToCharIndex(text, startByte);
                int next = nextByte < 0 ? text.Length : Utf8ByteOffsetToCharIndex(text, nextByte);
                if (next < start) next = start; // guard against non-monotonic clusters
                int len = Math.Max(1, next - start);

                // pen positions when known: a point includes the glyph's mark / GPOS x offset (the dots of an Arabic
                // letter sit right of its pen), the caret goes at the pen
                float x = pens != null ? pens[i] : result.Points[i].X;
                float nextX = i + 1 < count ? (pens != null ? pens[i + 1] : result.Points[i + 1].X) : result.Width;
                float width = Math.Max(0f, nextX - x);

                int symbol = 0;
                if (start >= 0 && start < text.Length)
                {
                    try { symbol = char.ConvertToUtf32(text, start); } catch { symbol = text[start]; }
                }

                glyphs[i] = new LineGlyph
                {
                    Id = (ushort)result.Codepoints[i],
                    Symbol = symbol,
                    IsAvailable = true,
                    Source = text,
                    StartIndex = start,
                    Length = len,
                    Position = x,
                    Width = width,
                };
            }

            return glyphs;
        }

        /// <summary>
        /// Maps a UTF-8 byte offset (as reported by <see cref="SKShaper"/> clusters) to the
        /// corresponding UTF-16 code-unit index in <paramref name="text"/>.
        /// </summary>
        private static int Utf8ByteOffsetToCharIndex(string text, int byteOffset)
        {
            if (byteOffset <= 0)
                return 0;

            int bytes = 0;
            int i = 0;
            while (i < text.Length)
            {
                if (bytes >= byteOffset)
                    return i;

                if (System.Text.Rune.DecodeFromUtf16(text.AsSpan(i), out var rune, out int charsConsumed)
                    == System.Buffers.OperationStatus.Done)
                {
                    bytes += rune.Utf8SequenceLength;
                    i += charsConsumed;
                }
                else
                {
                    bytes += 1; // lone surrogate / invalid: 1 replacement byte
                    i += 1;
                }
            }

            return text.Length;
        }

        public static SKSize GetResultSize(SKShaper.Result result)
        {
            if (result == null || result.Points.Length == 0)
                throw new ArgumentNullException(nameof(result));

            float minY = float.MaxValue;
            float maxY = float.MinValue;

            for (var i = 0; i < result.Points.Length; i++)
            {
                var point = result.Points[i];

                minY = Math.Min(minY, point.Y);
                maxY = Math.Max(maxY, point.Y);
            }

            float height = maxY - minY;

            return new SKSize(result.Width, height);
        }

        /// <summary>
        /// Shapes <paramref name="text"/> as <see cref="SKShaper.Shape(string, float, float, SKFont)"/> does and also
        /// returns each glyph's pen X (its point without the mark / GPOS x offset), where a caret goes. Null for empty
        /// text or a shaper without a typeface.
        /// </summary>
        public static SKShaper.Result GetShapedText(SKShaper shaper, string text, SKFont font, out float[] pens,
            bool rightToLeft = false)
        {
            pens = null;
            if (string.IsNullOrEmpty(text) || shaper?.Typeface == null || font == null)
                return null;

            using var buffer = new HarfBuzzSharp.Buffer();
            buffer.AddUtf8(text); // as SKShaper: clusters are UTF-8 byte offsets
            buffer.GuessSegmentProperties();
            if (rightToLeft)
                buffer.Direction = HarfBuzzSharp.Direction.RightToLeft;
            var result = shaper.Shape(buffer, 0, 0, font);

            var positions = buffer.GlyphPositions;
            if (positions.Length != result.Points.Length)
                return result;
            long advances = 0;
            foreach (var p in positions)
                advances += p.XAdvance;
            var k = advances != 0 ? result.Width / advances : 0f;
            pens = new float[positions.Length];
            long pen = 0;
            for (var i = 0; i < positions.Length; i++)
            {
                pens[i] = pen * k;
                pen += positions[i].XAdvance;
            }
            return result;
        }

        public static SKShaper.Result GetShapedText(SKShaper shaper, string text, float x, float y, SKPaint paint, SKFont font)
        {
            if (string.IsNullOrEmpty(text))
                return null;

            if (shaper == null)
                throw new ArgumentNullException(nameof(shaper));
            if (font == null)
                throw new ArgumentNullException(nameof(font));

            if (shaper.Typeface == null)
                return null;

            // shape the text
            var result = shaper.Shape(text, x, y, font);

            return result;
        }

        public static List<UsedGlyph> GetGlyphs(string text, SKTypeface typeface)
        {
            if (typeface == null)
                typeface = SkiaFontManager.DefaultTypeface;

            var glyphIds = typeface.GetGlyphs(text);
            var results = new List<UsedGlyph>(glyphIds.Length);
            int glyphIndex = 0;

            if (!string.IsNullOrEmpty(text))
            {
                ReadOnlySpan<char> textSpan = text.AsSpan();
                int i = 0;

                while (i < textSpan.Length)
                {
                    // Use DecodeFromUtf16 instead of TryCreate
                    OperationStatus status =
                        Rune.DecodeFromUtf16(textSpan.Slice(i), out Rune rune, out int charsConsumed);

                    if (status == OperationStatus.Done)
                    {
                        int codePoint = rune.Value;

                        var usedGlyph = new UsedGlyph
                        {
                            Id = (ushort)(glyphIndex < glyphIds.Length ? glyphIds[glyphIndex] : 0),
                            Symbol = codePoint,
                            IsAvailable =
                                (glyphIndex < glyphIds.Length && glyphIds[glyphIndex] != 0) ||
                                IsGlyphAlwaysAvailable(rune.ToString()),
                            StartIndex = i,
                            Length = charsConsumed,
                            Source = text // Assign the original text
                        };

                        results.Add(usedGlyph);
                        glyphIndex++;
                        i += charsConsumed;
                    }
                    else
                    {
                        // Handle invalid rune, possibly replace with fallback
                        var usedGlyph = new UsedGlyph
                        {
                            Id = 0, // Assuming 0 is the fallback glyph ID
                            Symbol = textSpan[i],
                            IsAvailable = false,
                            StartIndex = i,
                            Length = 1,
                            Source = text // Assign the original text
                        };
                        results.Add(usedGlyph);
                        glyphIndex++;
                        i++;
                    }
                }
            }

            return results;
        }

        public static bool IsGlyphAlwaysAvailable(string glyphText)
        {
            return glyphText == "\n"
                || glyphText == "\r"
                || glyphText == "\u2028"
                || glyphText == "\u2029";
        }

        /// <summary>
        /// True when any character of <paramref name="text"/> needs shaping (<see cref="UnicodeNeedsShaping"/>): complex
        /// scripts that join or reorder, right-to-left scripts, emoji sequences. Decides shaping from the text itself, not
        /// from font fallback, so Arabic and Hebrew are shaped in every font that has their glyphs.
        /// </summary>
        public static bool TextNeedsShaping(ReadOnlySpan<char> text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                int cp = text[i];
                if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                {
                    cp = char.ConvertToUtf32(text[i], text[i + 1]);
                    i++;
                }
                else if (cp < 0x0590)
                {
                    continue; // Latin, Greek, Cyrillic, Armenian: never shaped
                }

                if (UnicodeNeedsShaping(cp))
                    return true;
            }

            return false;
        }

        public static bool UnicodeNeedsShaping(int unicodeCharacter)
        {
            if (EmojiData.IsEmoji(unicodeCharacter))
                return true;

            // Emoji skin tone modifiers (Fitzpatrick scale)
            if (unicodeCharacter >= 0x1F3FB && unicodeCharacter <= 0x1F3FF) return true;

            // Hebrew: right to left, drawn in storage order (reversed) when not shaped
            if (unicodeCharacter >= 0x0590 && unicodeCharacter <= 0x05FF) return true;

            // Arabic Unicode range
            if (unicodeCharacter >= 0x0600 && unicodeCharacter <= 0x06FF) return true;

            // Arabic Supplement
            if (unicodeCharacter >= 0x0750 && unicodeCharacter <= 0x077F) return true;

            // NKo, Samaritan, Mandaic, Syriac Supplement, Arabic Extended (all right to left)
            if (unicodeCharacter >= 0x07C0 && unicodeCharacter <= 0x08FF) return true;

            // Hebrew and Arabic presentation forms A, Arabic presentation forms B
            if (unicodeCharacter >= 0xFB1D && unicodeCharacter <= 0xFDFF) return true;
            if (unicodeCharacter >= 0xFE70 && unicodeCharacter <= 0xFEFF) return true;

            // Syriac Unicode range
            if (unicodeCharacter >= 0x0700 && unicodeCharacter <= 0x074F) return true;

            // Thaana Unicode range
            if (unicodeCharacter >= 0x0780 && unicodeCharacter <= 0x07BF) return true;

            // Devanagari Unicode range
            if (unicodeCharacter >= 0x0900 && unicodeCharacter <= 0x097F) return true;

            // Bengali Unicode range
            if (unicodeCharacter >= 0x0980 && unicodeCharacter <= 0x09FF) return true;

            // Gurmukhi Unicode range
            if (unicodeCharacter >= 0x0A00 && unicodeCharacter <= 0x0A7F) return true;

            // Gujarati Unicode range
            if (unicodeCharacter >= 0x0A80 && unicodeCharacter <= 0x0AFF) return true;

            // Oriya Unicode range
            if (unicodeCharacter >= 0x0B00 && unicodeCharacter <= 0x0B7F) return true;

            // Tamil Unicode range
            if (unicodeCharacter >= 0x0B80 && unicodeCharacter <= 0x0BFF) return true;

            // Telugu Unicode range
            if (unicodeCharacter >= 0x0C00 && unicodeCharacter <= 0x0C7F) return true;

            // Kannada Unicode range
            if (unicodeCharacter >= 0x0C80 && unicodeCharacter <= 0x0CFF) return true;

            // Malayalam Unicode range
            if (unicodeCharacter >= 0x0D00 && unicodeCharacter <= 0x0D7F) return true;

            // Sinhala Unicode range
            if (unicodeCharacter >= 0x0D80 && unicodeCharacter <= 0x0DFF) return true;

            // Thai Unicode range
            if (unicodeCharacter >= 0x0E00 && unicodeCharacter <= 0x0E7F) return true;

            // Lao Unicode range
            if (unicodeCharacter >= 0x0E80 && unicodeCharacter <= 0x0EFF) return true;

            // Tibetan Unicode range
            if (unicodeCharacter >= 0x0F00 && unicodeCharacter <= 0x0FFF) return true;

            // Myanmar Unicode range
            if (unicodeCharacter >= 0x1000 && unicodeCharacter <= 0x109F) return true;

            // Georgian Unicode range
            if (unicodeCharacter >= 0x10A0 && unicodeCharacter <= 0x10FF) return true;

            // Hangul Jamo (Korean) Unicode range
            if (unicodeCharacter >= 0x1100 && unicodeCharacter <= 0x11FF) return true;

            // Ethiopic Unicode range
            if (unicodeCharacter >= 0x1200 && unicodeCharacter <= 0x137F) return true;

            // Khmer Unicode range
            if (unicodeCharacter >= 0x1780 && unicodeCharacter <= 0x17FF) return true;

            // Mongolian Unicode range
            if (unicodeCharacter >= 0x1800 && unicodeCharacter <= 0x18AF) return true;


            return false;
        }

        public static bool NeedsRTL(string text)
        {
            // Check if the text is null or empty
            if (string.IsNullOrEmpty(text)) return false;

            // Iterate over each character in the text
            foreach (char c in text)
            {
                int unicodeCharacter = c;

                // Check if the character's script is traditionally RTL
                // Arabic, Hebrew, Syriac, Thaana, etc.
                if ((unicodeCharacter >= 0x0600 && unicodeCharacter <= 0x06FF) || // Arabic
                    (unicodeCharacter >= 0x0590 && unicodeCharacter <= 0x05FF) || // Hebrew
                    (unicodeCharacter >= 0x0700 && unicodeCharacter <= 0x074F) || // Syriac
                    (unicodeCharacter >= 0x0780 && unicodeCharacter <= 0x07BF) || // Thaana
                    (unicodeCharacter >= 0x0800 && unicodeCharacter <= 0x083F)) // Samaritan
                {
                    return true;
                }
            }

            // If no RTL characters found, return false
            return false;
        }

        /// <summary>
        /// Returns new totalHeight
        /// </summary>
        /// <param name="result"></param>
        /// <param name="span"></param>
        /// <param name="font">the span's font, null for the label's own: the line is as tall as the larger of them</param>
        /// <param name="totalHeight"></param>
        /// <param name="isNewParagraph"></param>
        /// <param name="needsShaping"></param>
        float AddEmptyLine(List<TextLine> result, TextSpan span, SKFont font,
            float totalHeight, bool isNewParagraph, bool needsShaping)
        {
            bool assingnIsNewParagraph = isNewParagraph;
            var widthBlock = 0;
            var ascent = -FontMetrics.Ascent;
            var descent = FontMetrics.Descent;
            if (font != null)
            {
                var metrics = font.Metrics;
                ascent = Math.Max(ascent, -metrics.Ascent);
                descent = Math.Max(descent, metrics.Descent);
            }
            var heightBlock = TextLineHeight(ascent, descent);

            var chunk = new LineSpan()
            {
                NeedsShaping = needsShaping,
                Glyphs = Array.Empty<LineGlyph>(),
                Text = "",
                Span = span,
                Size = new(widthBlock, heightBlock)
            };

            var addLine = new TextLine()
            {
                Value = "",
                IsNewParagraph = assingnIsNewParagraph,
                Width = widthBlock,
                Spans = new() { chunk },
                Height = heightBlock,
                Ascent = ascent,
                Descent = descent
            };

            result.Add(addLine);

            if (assingnIsNewParagraph && result.Count > 1)
            {
                totalHeight += (float)SpaceBetweenParagraphs;
            }

            return totalHeight;
        }

        /// <summary>
        /// The space between paragraphs in pixels: the height of a line with its spacing times ParagraphSpacing.
        /// </summary>
        public double SpaceBetweenParagraphs
        {
            get { return LineHeightWithSpacing * ParagraphSpacing; }
        }

        /// <summary>
        /// Pixels the first <paramref name="count"/> lines take as drawn when each line has its own height
        /// (<see cref="LineHeightUniform"/> false): their heights, the space between them and the paragraph spacing
        /// above each paragraph after the first.
        /// </summary>
        public float GetLinesHeightPixels(int count)
        {
            var lines = Lines;
            if (lines == null)
                return 0;
            count = Math.Min(count, lines.Length);
            double height = 0;
            for (int i = 0; i < count; i++)
            {
                height += lines[i].Height;
                if (i > 0 && lines[i].IsNewParagraph)
                    height += SpaceBetweenParagraphs;
                if (i < count - 1)
                    height += GetSpaceBetweenLines(lines[i].Height);
            }
            return (float)height;
        }

        public double GetSpaceBetweenLines(float lineHeight)
        {
            if (FontMetrics.Leading > 0)
            {
                return FontMetrics.Leading * LineSpacing;
            }
            else if (LineSpacing != 1)
            {
                return lineHeight * (LineSpacing - 1);
            }

            return 0;
        }


        protected void ResetTextCalculations()
        {
            IsCut = false;
            NeedMeasure = true;
            _lastDecomposed = null;
            RenderLimit = -1;
        }

        [EditorBrowsable(EditorBrowsableState.Never)]
        public double SpaceBetweenLines
        {
            get { return GetSpaceBetweenLines(LineHeightPixels); }
        }

        /// <summary>
        /// The height of a line and the space after it, in pixels.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public double LineHeightWithSpacing
        {
            get { return LineHeightPixels + SpaceBetweenLines; }
        }

        #endregion

        #region FONT

        /// <summary>
        /// Pixels the font's glyphs can paint ABOVE the ascent (FontMetrics.Top, e.g. accented capitals) and BELOW
        /// FontMetrics.Descent (FontMetrics.Bottom). The line box is ascent + descent on every platform, so this ink lands
        /// outside the measured rect: reported through ComputeEffectsMargin so a cached label (the
        /// default Operations cache draws the picture clipped to its recording area) keeps it.
        /// </summary>
        float _glyphOvershootTop;
        float _glyphOvershootBottom;

        /// <summary>
        /// Pixels of ink left of a line's first glyph origin (the hook of a "j", a synthetic italic descender) and right
        /// of its last glyph's advance: past the label's box at its edges, reported through ComputeEffectsMargin so a
        /// cached label keeps them. Measured on the edge characters of every line (see <see cref="UpdateInkOverhang"/>).
        /// </summary>
        float _inkOverhangLeft;
        float _inkOverhangRight;

        /// <summary>
        /// Measures the ink of the first and last characters of each line's first and last runs past their advance
        /// box, the largest on each side.
        /// </summary>
        void UpdateInkOverhang(TextLine[] lines)
        {
            float left = 0, right = 0;
            if (lines != null)
            {
                foreach (var line in lines)
                {
                    if (line?.Spans == null || line.Spans.Count == 0)
                        continue;
                    InkOverhang(line.Spans[0], ref left, ref right, true);
                    InkOverhang(line.Spans[^1], ref left, ref right, false);
                }
            }

            if (left != _inkOverhangLeft || right != _inkOverhangRight)
            {
                _inkOverhangLeft = left;
                _inkOverhangRight = right;
                InvalidateEffectsMargin();
            }
        }

        void InkOverhang(LineSpan run, ref float left, ref float right, bool atLineStart)
        {
            var text = run.Text;
            if (string.IsNullOrEmpty(text) || run.Span is IDrawnTextSpan)
                return;
            var font = run.Span?.Font ?? FontDefault;
            if (font == null)
                return;

            // both ends of the run: a right-to-left run shows its last character at the left
            var firstLength = System.Globalization.StringInfo.GetNextTextElementLength(text, 0);
            var lastStart = 0;
            for (var i = 0; i < text.Length; i += System.Globalization.StringInfo.GetNextTextElementLength(text, i))
                lastStart = i;
            Edge(font, text.AsSpan(0, firstLength), atLineStart, ref left, ref right);
            if (lastStart > 0)
                Edge(font, text.AsSpan(lastStart), atLineStart, ref left, ref right);
        }

        static void Edge(SKFont font, ReadOnlySpan<char> piece, bool atLineStart, ref float left, ref float right)
        {
            var advance = font.MeasureText(piece, out var bounds);
            if (atLineStart)
                left = Math.Max(left, -bounds.Left);
            else
                right = Math.Max(right, bounds.Right - advance);
        }

        // the default font's metrics, read again only when that font changed: a native read per measure of every label
        float _metricsSize = -1f, _metricsSkewX = float.NaN;
        SKTypeface _metricsTypeface;
        bool _metricsEmbolden;
        SKFont _metricsFont;

        void UpdateFontMetrics(SKPaint paint, SKFont font)
        {
            if (ReferenceEquals(font, FontDefault))
            {
                var size = font.Size;
                if (!ReferenceEquals(_metricsFont, font) || size != _metricsSize
                    || !ReferenceEquals(_metricsTypeface, _fontDefaultTypeface)
                    || _metricsEmbolden != _fontDefaultEmbolden || !_metricsSkewX.Equals(_fontDefaultSkewX))
                {
                    FontMetrics = font.Metrics;
                    _metricsFont = font;
                    _metricsSize = size;
                    _metricsTypeface = _fontDefaultTypeface;
                    _metricsEmbolden = _fontDefaultEmbolden;
                    _metricsSkewX = _fontDefaultSkewX;
                }
            }
            else
            {
                FontMetrics = font.Metrics;
                _metricsFont = null;
            }
            var ascent = -FontMetrics.Ascent;
            LineHeightPixels =
                (float)Math.Round((ascent + FontMetrics.Descent) *
                                  LineHeight); //PaintText.FontSpacing;
            fontUnderline = FontMetrics.UnderlinePosition.GetValueOrDefault();

            var overshootTop = Math.Max(0f, -FontMetrics.Top - ascent);
            var overshootBottom = Math.Max(0f, FontMetrics.Bottom - FontMetrics.Descent);
            if (overshootTop != _glyphOvershootTop || overshootBottom != _glyphOvershootBottom)
            {
                _glyphOvershootTop = overshootTop;
                _glyphOvershootBottom = overshootBottom;
                InvalidateEffectsMargin();
            }

            if (!string.IsNullOrEmpty(this.MonoForDigits))
            {
                charMonoWidthPixels = MeasureTextWidthWithAdvance(paint, font, this.MonoForDigits);
            }
            else
            {
                charMonoWidthPixels = 0;
            }
        }

        /// <summary>
        /// A new TypeFace was set
        /// </summary>
        protected virtual void OnFontUpdated()
        {
            GliphsInvalidated = true;
            NeedMeasure = true;
        }

        protected bool GliphsInvalidated = true;

        /// <summary>
        /// The current lines were laid out on an unbounded width (no wrapping): reused for any later width at least
        /// as wide while nothing changes (see OnMeasuring).
        /// </summary>
        bool _linesFromUnboundedWidth;
        float _linesUnboundedScale;
        float _linesUnboundedHeight;

        // per label: guards this label's text, spans and glyphs between the render thread, background bakes and the
        // cell preparation worker; one lock per label, so labels drawn on different threads never wait on each other.
        protected readonly object LockSetup = new();

        // the font manager's caches are not thread-safe; resolving a font is rare (on a font change only)
        static readonly object LockFonts = new();

        protected string _fontFamily;
        protected string _fontFamilyFallback;

        /// <summary>
        /// The first font of <see cref="FontFamilyFallback"/>, null when none is set.
        /// </summary>
        protected SKTypeface TypeFaceFallback;

        /// <summary>
        /// The fonts of <see cref="FontFamilyFallback"/>, in the order they are tried.
        /// </summary>
        protected SKTypeface[] TypeFaceFallbacks = Array.Empty<SKTypeface>();

        public static readonly BindableProperty FontFamilyFallbackProperty = BindableProperty.Create(nameof(FontFamilyFallback),
            typeof(string), typeof(SkiaLabel), string.Empty, propertyChanged: NeedUpdateFont);

        /// <summary>
        /// Fonts for the glyphs the label's own font does not have: one alias, or several separated by commas,
        /// tried in order ("FontSymbols, FontEmoji"). A plain label draws each missing glyph with the first of them
        /// that has it, the rest of the text keeps its font; SkiaRichLabel tries them before asking the system.
        /// With <see cref="AutoFont"/> the whole label switches to the font of its first glyph instead.
        /// </summary>
        public string FontFamilyFallback
        {
            get { return (string)GetValue(FontFamilyFallbackProperty); }
            set { SetValue(FontFamilyFallbackProperty, value); }
        }

        /// <summary>
        /// Font runs of a plain label (no <see cref="Spans"/>) whose text has glyphs missing from its font that a
        /// <see cref="FontFamilyFallback"/> font has: the label is laid out and drawn as these spans, each in the font
        /// that has its glyphs. Null when every glyph is in the label's font or no fallback is set.
        /// </summary>
        List<TextSpan> _fallbackRuns;

        char _fallbackRunsCharacter;

        void DisposeFallbackRuns()
        {
            if (_fallbackRuns == null)
                return;

            foreach (var span in _fallbackRuns)
                DisposeObject(span);
            _fallbackRuns = null;
        }

        /// <summary>
        /// Emoji sequence parts that must stay in the font of the glyph before them: joiner, variation selectors,
        /// skin tones, keycap, tags.
        /// </summary>
        static bool JoinsPreviousGlyph(int symbol) =>
            symbol == 0x200D || symbol == 0x20E3
            || symbol >= 0xFE00 && symbol <= 0xFE0F
            || symbol >= 0x1F3FB && symbol <= 0x1F3FF
            || symbol >= 0xE0020 && symbol <= 0xE007F;

        void BuildFallbackRuns()
        {
            DisposeFallbackRuns();

            if (AutoFont || TypeFaceFallbacks.Length == 0 || Glyphs == null)
                return;

            var missing = false;
            foreach (var glyph in Glyphs)
            {
                if (!glyph.IsAvailable)
                {
                    missing = true;
                    break;
                }
            }

            if (!missing)
                return;

            var text = TextInternal;
            var mainFace = FontDefault.Typeface;
            var fallbackGlyphs = new List<UsedGlyph>[TypeFaceFallbacks.Length];
            for (var k = 0; k < fallbackGlyphs.Length; k++)
                fallbackGlyphs[k] = GetGlyphs(text, TypeFaceFallbacks[k]);

            var italic = (FontAttributes & FontAttributes.Italic) != 0;
            var bold = (FontAttributes & FontAttributes.Bold) != 0;
            var runs = new List<TextSpan>();
            var sb = new StringBuilder();
            SKTypeface runFace = null;
            var runShape = false;

            void Flush()
            {
                if (sb.Length == 0)
                    return;

                var span = new TextSpan
                {
                    Text = sb.ToString(),
                    TypeFace = runFace,
                    NeedShape = runShape,
                    IsBold = bold,
                    IsItalic = italic,
                };
                span.Parent = this; // last: the span reads FallbackCharacter from it
                runs.Add(span);
                sb.Clear();
                runShape = false;
            }

            for (var i = 0; i < Glyphs.Count; i++)
            {
                var glyph = Glyphs[i];
                var face = mainFace;
                var replace = false;

                if (runFace != null && runFace != mainFace && JoinsPreviousGlyph(glyph.Symbol))
                {
                    face = runFace;
                }
                else if (!glyph.IsAvailable)
                {
                    face = null;
                    for (var k = 0; k < fallbackGlyphs.Length; k++)
                    {
                        if (i < fallbackGlyphs[k].Count && fallbackGlyphs[k][i].IsAvailable)
                        {
                            face = TypeFaceFallbacks[k];
                            break;
                        }
                    }

                    if (face == null)
                    {
                        face = mainFace;
                        replace = true;
                    }
                }

                if (face != runFace)
                    Flush();
                runFace = face;

                if (replace)
                    sb.Append(FallbackCharacter);
                else
                    sb.Append(glyph.GetGlyphText());

                if (face != mainFace && UnicodeNeedsShaping(glyph.Symbol))
                    runShape = true;
            }

            Flush();

            _fallbackRuns = runs;
            _fallbackRunsCharacter = FallbackCharacter;
        }

        protected virtual void UpdateFont()
        {
            if (IsDisposed || IsDisposing)
                return;

            lock (LockSetup)
            {
                if (_fontFamily != FontFamily
                    || _fontFamilyFallback != FontFamilyFallback
                    || _fontWeight != FontWeight
                    || _fontFamily == null
                    || TypeFace == null)
                {
                    _fontFamily = FontFamily;
                    _fontFamilyFallback = FontFamilyFallback;
                    _fontWeight = FontWeight;

                    SKTypeface replaceFont;
                    lock (LockFonts)
                    {
                        TypeFaceFallbacks = string.IsNullOrEmpty(FontFamilyFallback)
                            ? Array.Empty<SKTypeface>()
                            : FontFamilyFallback
                                .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                                .Select(alias => SkiaFontManager.Instance.GetFont(alias))
                                .Where(face => face != null)
                                .ToArray();
                        TypeFaceFallback = TypeFaceFallbacks.Length > 0 ? TypeFaceFallbacks[0] : null;

                        replaceFont = SkiaFontManager.Instance.GetFont(_fontFamily, _fontWeight);
                    }

                    if (replaceFont == null)
                    {
                        Super.Log($"Failed to load font {_fontFamily} with weight {_fontWeight}. Using default.");
                        _replaceFont = SkiaFontManager.DefaultTypeface;
                    }
                    else
                    {
                        _replaceFont = replaceFont;
                    }
                }

                InvalidateText();
            }
        }


        protected void ReplaceFont()
        {
            if (_replaceFont == TypeFace)
                return;

            var newFont = _replaceFont;
            bool updated = false;
            if (newFont != null) //new legal font
            {
                TypeFace = newFont;
                updated = true;
            }

            if (TypeFace == null) //unacceptable state
            {
                TypeFace = SkiaFontManager.DefaultTypeface;
                updated = true;
            }

            if (updated) //update
            {
                _replaceFont = null;
                OnFontUpdated();
            }
        }

        protected static void NeedUpdateFont(BindableObject bindable, object oldvalue, object newvalue)
        {
            var control = bindable as SkiaLabel;
            {
                if (control != null && !control.IsDisposed)
                {
                    control.UpdateFont();
                }
            }
        }

        #endregion

        #region ALLOCATIONS

        void CleanAllocations()
        {
            if (PaintDefault != null)
            {
                PaintDefault.Dispose();
                PaintDefault = null;
            }

            FontDefault?.Dispose();
            FontDefault = null;

            PaintStroke?.Dispose();
            PaintStroke = null;
            FontStroke?.Dispose();
            FontStroke = null;

            PaintShadow?.Dispose();
            PaintShadow = null;
            FontShadow?.Dispose();
            FontShadow = null;

            PaintDeco?.Dispose();
            PaintDeco = null;
            Shaper?.Dispose();
            Shaper = null;
        }
        public SKFont FontDefault;
        public SKPaint PaintDefault = new SKPaint { IsAntialias = true, IsDither = true };
        private float _paintDefaultStrokeWidth = -1f;
        private float _fontDefaultSize = -1f;
        private SKTypeface _fontDefaultTypeface;
        private bool _fontDefaultEmbolden;
        private float _fontDefaultSkewX = float.NaN;
        private SKFontEdging _fontDefaultEdging = (SKFontEdging)(-1);
        private bool? _fontDefaultSubpixel;

        public SKPaint PaintStroke = new SKPaint { IsAntialias = true, IsDither = true };
        public SKFont FontStroke;
        private float _fontStrokeSize = -1f;
        private SKTypeface _fontStrokeTypeface;
        private float _fontStrokeSkewX = float.NaN;

        public SKPaint PaintShadow = new SKPaint { IsAntialias = true, IsDither = true };
        public SKFont FontShadow;
        private float _fontShadowSize = -1f;
        private SKTypeface _fontShadowTypeface;
        private float _fontShadowSkewX = float.NaN;

        public SKPaint PaintDeco = new SKPaint { };

        protected void SetupShaper(SKTypeface typeface)
        {
            if (Shaper == null || Shaper.Typeface != typeface)
            {
                var kill = Shaper;
                Shaper = new SKShaper(typeface);
                DisposeObject(kill);
            }
        }

        protected SKShaper Shaper;

        #endregion


        [EditorBrowsable(EditorBrowsableState.Never)]
        public int LinesCount { get; protected set; } = 1;

        [EditorBrowsable(EditorBrowsableState.Never)]
        public TextLine[] Lines { get; protected set; }

        [EditorBrowsable(EditorBrowsableState.Never)]
        public float LineHeightPixels { get; protected set; }

        [EditorBrowsable(EditorBrowsableState.Never)]
        public List<UsedGlyph> Glyphs { get; protected set; } = new();

        [EditorBrowsable(EditorBrowsableState.Never)]
        public float MeasuredLineHeight { get; protected set; }

        [EditorBrowsable(EditorBrowsableState.Never)]
        public double UsingFontSize { get; set; }

        [EditorBrowsable(EditorBrowsableState.Never)]
        public bool IsCut { get; protected set; }

        protected float charMonoWidthPixels;
        protected int RenderLimit = -1;
        protected float fontUnderline;

        private DecomposedText _lastDecomposed;

        private int _fontWeight;
        private static float _scaleResampleText = 1.0f;
        private SKTypeface _replaceFont;

        public static string Trail = "..";


        #region STATIC BINDABLE PROPERTIES

        public static readonly BindableProperty FontAttributesProperty = BindableProperty.Create(nameof(FontAttributes),
            typeof(FontAttributes),
            typeof(SkiaLabel),
            FontAttributes.None,
            propertyChanged: NeedUpdateFont);

        [TypeConverter(typeof(DrawnFontAttributesConverter))]
        public FontAttributes FontAttributes
        {
            get { return (FontAttributes)GetValue(FontAttributesProperty); }
            set { SetValue(FontAttributesProperty, value); }
        }

        public static readonly BindableProperty DrawWhenEmptyProperty = BindableProperty.Create(nameof(Tag),
            typeof(bool),
            typeof(SkiaLabel),
            true, propertyChanged: NeedInvalidateMeasure);

        public bool DrawWhenEmpty
        {
            get { return (bool)GetValue(DrawWhenEmptyProperty); }
            set { SetValue(DrawWhenEmptyProperty, value); }
        }

        /// <summary>
        /// Forces per-character glyph position measurement. Required for cursor/caret hit-testing in drawn editors.
        /// Slightly more expensive than the default simple-path measurement.
        /// </summary>
        public bool NeedsGlyphPositions { get; set; }

        public static readonly BindableProperty KeepSpacesOnLineBreaksProperty = BindableProperty.Create(
            nameof(KeepSpacesOnLineBreaks),
            typeof(bool),
            typeof(SkiaLabel),
            false,
            propertyChanged: NeedInvalidateMeasure);

        /// <summary>
        /// Normally space is remove at the end of a line break for display (this property is false by default).
        /// In case you need to keep it to create custom controls set this to true.
        /// </summary>
        public bool KeepSpacesOnLineBreaks
        {
            get { return (bool)GetValue(KeepSpacesOnLineBreaksProperty); }
            set { SetValue(KeepSpacesOnLineBreaksProperty, value); }
        }


        public static readonly BindableProperty FontWeightProperty = BindableProperty.Create(
            nameof(FontWeight),
            typeof(int),
            typeof(SkiaLabel),
            0, propertyChanged: NeedUpdateFont);

        /// <summary>
        /// Gets or sets the weight (thickness) of the font.
        /// </summary>
        /// <remarks>
        /// Font weight is specified as an integer value, typically in the range of 100-900:
        /// 
        /// - 100: Thin
        /// - 200: Extra Light (Ultra Light)
        /// - 300: Light
        /// - 400: Normal/Regular (default)
        /// - 500: Medium
        /// - 600: Semi Bold (Demi Bold)
        /// - 700: Bold
        /// - 800: Extra Bold (Ultra Bold)
        /// - 900: Black (Heavy)
        /// 
        /// This property requires that fonts be properly registered with font weight information.
        /// Use the following approach in your MauiProgram.cs:
        /// 
        /// ```csharp
        /// fonts.AddFont("Roboto-Light.ttf", "Roboto", FontWeight.Light);
        /// fonts.AddFont("Roboto-Regular.ttf", "Roboto", FontWeight.Regular);
        /// fonts.AddFont("Roboto-Medium.ttf", "Roboto", FontWeight.Medium);
        /// fonts.AddFont("Roboto-Bold.ttf", "Roboto", FontWeight.Bold);
        /// ```
        /// 
        /// A value of 0 means the default weight will be used.
        /// </remarks>
        public int FontWeight
        {
            get { return (int)GetValue(FontWeightProperty); }
            set { SetValue(FontWeightProperty, value); }
        }

        public static readonly BindableProperty AutoFontProperty = BindableProperty.Create(
            nameof(AutoFont),
            typeof(bool),
            typeof(SkiaLabel),
            false, propertyChanged: NeedUpdateFont);

        /// <summary>
        /// Find and set system font where the first glyph in text is present
        /// </summary>
        public bool AutoFont
        {
            get { return (bool)GetValue(AutoFontProperty); }
            set { SetValue(AutoFontProperty, value); }
        }

        public static readonly BindableProperty TypeFaceProperty = BindableProperty.Create(
            nameof(TypeFace),
            typeof(SKTypeface),
            typeof(SkiaLabel),
            defaultValue: null,
            propertyChanged: NeedUpdateFont);

        public SKTypeface TypeFace
        {
            get { return (SKTypeface)GetValue(TypeFaceProperty); }
            set { SetValue(TypeFaceProperty, value); }
        }

        public static readonly BindableProperty HorizontalTextAlignmentProperty = BindableProperty.Create(
            nameof(HorizontalTextAlignment),
            typeof(DrawTextAlignment),
            typeof(SkiaLabel),
            defaultValue: DrawTextAlignment.Start,
            propertyChanged: NeedInvalidateMeasure);

        /// <summary>
        /// Gets or sets the horizontal alignment of text within the label.
        /// </summary>
        /// <remarks>
        /// Available alignment options:
        /// - Start: Aligns text to the left (or right in RTL languages)
        /// - Center: Centers text horizontally
        /// - End: Aligns text to the right (or left in RTL languages)
        /// - FillWords: Stretches text to fill the width by adjusting word spacing
        /// - FillWordsFull: Similar to FillWords but with more aggressive stretching
        /// - FillCharacters: Stretches text by adjusting character spacing
        /// - FillCharactersFull: Similar to FillCharacters but with more aggressive stretching
        /// 
        /// The Fill options are useful for justified text alignment, creating evenly
        /// distributed text that spans the entire width of the label.
        /// </remarks>
        public DrawTextAlignment HorizontalTextAlignment
        {
            get { return (DrawTextAlignment)GetValue(HorizontalTextAlignmentProperty); }
            set { SetValue(HorizontalTextAlignmentProperty, value); }
        }

        /// <summary>
        /// Override for alignment calculations when the label lives inside an unconstrained (infinite-width)
        /// scroll. Set this in pixels to the parent's visible viewport width so Center/End text alignment
        /// offsets are computed against the real visible area rather than the scroll content width.
        /// When 0 (default) the label's own rectDraw width is used (normal case).
        /// </summary>
        public float ViewportConstraintWidth { get; set; }

        public static readonly BindableProperty VerticalTextAlignmentProperty = BindableProperty.Create(
            nameof(VerticalTextAlignment),
            typeof(TextAlignment),
            typeof(SkiaLabel),
            defaultValue: TextAlignment.Start,
            propertyChanged: NeedInvalidateMeasure);

        /// <summary>
        /// Gets or sets the vertical alignment of text within the label.
        /// </summary>
        /// <remarks>
        /// Available alignment options:
        /// - Start: Aligns text to the top of the label
        /// - Center: Centers text vertically within the label
        /// - End: Aligns text to the bottom of the label
        /// 
        /// This property is particularly useful when the label height is larger than
        /// the text content height, allowing control over where the text is positioned
        /// vertically within the available space.
        /// </remarks>
        public TextAlignment VerticalTextAlignment
        {
            get { return (TextAlignment)GetValue(VerticalTextAlignmentProperty); }
            set { SetValue(VerticalTextAlignmentProperty, value); }
        }


        public static readonly BindableProperty LineHeightProperty = BindableProperty.Create(
            nameof(LineHeight),
            typeof(double),
            typeof(SkiaLabel),
            1.0,
            propertyChanged: NeedUpdateFont);

        /// <summary>
        /// Gets or sets the line height as a multiple of the font size, multiplier of how much space will be allocated for a line.
        /// Note that this is different from LineSpacing.
        /// </summary>
        public double LineHeight
        {
            get { return (double)GetValue(LineHeightProperty); }
            set { SetValue(LineHeightProperty, value); }
        }

        public static readonly BindableProperty SensorRotationProperty = BindableProperty.Create(
            nameof(SensorRotation),
            typeof(double),
            typeof(SkiaLabel),
            0.0,
            propertyChanged: NeedDraw);

        public double SensorRotation
        {
            get { return (double)GetValue(SensorRotationProperty); }
            set { SetValue(SensorRotationProperty, value); }
        }

        public static readonly BindableProperty FontFamilyProperty = BindableProperty.Create(
            nameof(FontFamily),
            typeof(string),
            typeof(SkiaLabel),
            defaultValue: string.Empty,
            propertyChanged: NeedUpdateFont);

        /// <summary>
        /// Gets or sets the font family name used for rendering the text.
        /// </summary>
        /// <remarks>
        /// Set this property to use a specific font for rendering text. You can use:
        /// 
        /// - System fonts: "Arial", "Helvetica", "Times New Roman", etc.
        /// - Custom fonts that have been registered with the app
        /// 
        /// For custom fonts, you need to:
        /// 1. Add the font file to your project (typically in Resources/Fonts folder)
        /// 2. Register it in MauiProgram.cs using:
        ///    ```csharp
        ///    fonts.AddFont("FontFileName.ttf", "CustomFontName");
        ///    ```
        /// 3. Reference it using the "CustomFontName" alias
        /// 
        /// When used with FontWeight, you can specify different weights of the same font family.
        /// 
        /// If empty (default), a fallback system font will be used.
        /// </remarks>
        public string FontFamily
        {
            get { return (string)GetValue(FontFamilyProperty); }
            set { SetValue(FontFamilyProperty, value); }
        }

        public static readonly BindableProperty MaxLinesProperty = BindableProperty.Create(nameof(MaxLines),
            typeof(int), typeof(SkiaLabel), -1,
            propertyChanged: NeedUpdateFont);

        /// <summary>
        /// Gets or sets the maximum number of lines to display.
        /// </summary>
        /// <remarks>
        /// This property limits the number of text lines rendered:
        /// 
        /// - -1 (default): No limit, all lines are displayed
        /// - 0: No limit, same as -1. To hide the label use IsVisible
        /// - 1: Single line only (similar to a single-line text field)
        /// - 2+: Specific number of lines maximum
        /// 
        /// When text exceeds the maximum number of lines, the overflow behavior is
        /// determined by the LineBreakMode property. For example, with LineBreakMode.TailTruncation,
        /// excess text will be replaced with an ellipsis (...).
        /// 
        /// This property is useful for creating fixed-height text areas or previews
        /// where you want to show only a limited number of lines.
        /// </remarks>
        public int MaxLines
        {
            get { return (int)GetValue(MaxLinesProperty); }
            set { SetValue(MaxLinesProperty, value); }
        }

        //public static readonly BindableProperty AllowUnicodeProperty = BindableProperty.Create(
        //    nameof(AllowUnicode),
        //    typeof(bool),
        //    typeof(SkiaLabel),
        //    true);

        //public bool AllowUnicode
        //{
        //    get { return (bool)GetValue(AllowUnicodeProperty); }
        //    set { SetValue(AllowUnicodeProperty, value); }
        //}


        public static readonly BindableProperty AutoSizeProperty = BindableProperty.Create(nameof(AutoSize),
            typeof(AutoSizeType), typeof(SkiaLabel),
            AutoSizeType.None,
            propertyChanged: NeedInvalidateMeasure);

        /// <summary>
        /// Gets or sets how the label changes its font size to fit or fill its box.
        /// </summary>
        /// <remarks>
        /// - None (default): the font size is FontSize.
        /// - FitHorizontal: shrinks the font until every paragraph fits the width on one line and nothing is cut;
        ///   never above FontSize, and back to FontSize when the text gets shorter or the label wider.
        /// - FitVertical: shrinks the font until the wrapped text is not cut by the height or MaxLines; never above FontSize.
        /// - FillHorizontal: grows the font from FontSize while the widest line has room in the width.
        /// - FillVertical: grows the font from FontSize while there is room for another line below the text.
        /// - FitFillHorizontal / FitFillVertical: shrink and grow on that axis, starting from the size used last
        ///   time; faster for text that changes often, and the size can go above FontSize.
        ///
        /// The label needs a size on that axis (a request or a constraint from its parent).
        /// Set AutoSizeText to compute the size from a sample text (for example the longest value expected)
        /// instead of the current Text, so the size does not change with every new value.
        ///
        /// The size is searched in 0.1px steps and each step lays out the text again, so a big change of size
        /// costs many layouts when the text or the box changes; nothing is spent while they stay the same.
        /// </remarks>
        public AutoSizeType AutoSize
        {
            get { return (AutoSizeType)GetValue(AutoSizeProperty); }
            set { SetValue(AutoSizeProperty, value); }
        }

        public static readonly BindableProperty AutoSizeTextProperty = BindableProperty.Create(
            nameof(AutoSizeText),
            typeof(string),
            typeof(SkiaLabel),
            null,
            propertyChanged: NeedInvalidateMeasure);

        /// <summary>
        /// Can use this text for auto-sizing the font instead if the real Text
        /// </summary>
        public string AutoSizeText
        {
            get { return (string)GetValue(AutoSizeTextProperty); }
            set { SetValue(AutoSizeTextProperty, value); }
        }

        public static readonly BindableProperty LineSpacingProperty = BindableProperty.Create(nameof(LineSpacing),
            typeof(double), typeof(SkiaLabel), 1.0,
            propertyChanged: NeedInvalidateMeasure);

        /// <summary>
        /// Default is 1.0
        /// </summary>
        public double LineSpacing
        {
            get { return (double)GetValue(LineSpacingProperty); }
            set { SetValue(LineSpacingProperty, value); }
        }

        public static readonly BindableProperty ParagraphSpacingProperty = BindableProperty.Create(
            nameof(ParagraphSpacing),
            typeof(double), typeof(SkiaLabel), 0.25,
            propertyChanged: NeedInvalidateMeasure);

        /// <summary>
        /// Default is 0.25
        /// </summary>
        public double ParagraphSpacing
        {
            get { return (double)GetValue(ParagraphSpacingProperty); }
            set { SetValue(ParagraphSpacingProperty, value); }
        }

        public static readonly BindableProperty CharacterSpacingProperty = BindableProperty.Create(
            nameof(CharacterSpacing),
            typeof(double), typeof(SkiaLabel), 1.0,
            propertyChanged: NeedInvalidateMeasure);

        /// <summary>
        /// Space between characters. 1 (default) is the normal spacing; each 1 above it adds one point between characters.
        /// </summary>
        public double CharacterSpacing
        {
            get { return (double)GetValue(CharacterSpacingProperty); }
            set { SetValue(CharacterSpacingProperty, value); }
        }

        public static readonly BindableProperty LineBreakModeProperty = BindableProperty.Create(
            nameof(LineBreakMode),
            typeof(LineBreakMode),
            typeof(SkiaLabel),
            LineBreakMode.TailTruncation,
            propertyChanged: NeedInvalidateMeasure);

        /// <summary>
        /// Gets or sets how text is handled when it exceeds the available width.
        /// </summary>
        /// <remarks>
        /// Available modes:
        /// - TailTruncation (default): Truncates at the end with an ellipsis (...)
        /// - HeadTruncation: Truncates at the beginning with an ellipsis
        /// - MiddleTruncation: Truncates in the middle with an ellipsis
        /// - CharacterWrap: Wraps to a new line at any character
        /// - WordWrap: Wraps to a new line at word boundaries
        /// - NoWrap: Does not wrap text; long text may be clipped or extend beyond container
        /// 
        /// This property only affects how text that doesn't fit in the available space is handled.
        /// It works in conjunction with MaxLines to control text overflow behavior.
        /// 
        /// For single-line text fields, TailTruncation is commonly used.
        /// For multi-line text, WordWrap is typically preferred.
        /// </remarks>
        public LineBreakMode LineBreakMode
        {
            get { return (LineBreakMode)GetValue(LineBreakModeProperty); }
            set { SetValue(LineBreakModeProperty, value); }
        }


        public static readonly BindableProperty FormatProperty = BindableProperty.Create(
            nameof(Format), typeof(string), typeof(SkiaLabel),
            string.Empty,
            propertyChanged: TextWasChanged);

        public string Format
        {
            get { return (string)GetValue(FormatProperty); }
            set { SetValue(FormatProperty, value); }
        }

        protected static void TextWasChanged(BindableObject bindable, object oldvalue, object newvalue)
        {
            if (bindable is SkiaLabel control)
            {
                control.OnTextChanged();
            }
        }

        /// <summary>
        /// Gets or sets the text content to be displayed by the label.
        /// </summary>
        /// <remarks>
        /// This is the primary property for setting simple text content. For rich text with
        /// multiple styles, use the Spans collection or FormattedText property instead.
        /// 
        /// The text supports:
        /// - Multiline content (use newline characters)
        /// - Text transformations via TextTransform property
        /// - Truncation via LineBreakMode property
        /// - Auto-sizing via AutoSize property
        /// 
        /// While Spans has items the label draws them and Text is not shown. Clear Spans to go back to Text.
        /// </remarks>
        public string Text
        {
            get { return (string)GetValue(TextProperty); }
            set { SetValue(TextProperty, value); }
        }

        public static readonly BindableProperty TextProperty = BindableProperty.Create(
            nameof(Text), typeof(string), typeof(SkiaLabel),
            string.Empty,
            propertyChanged: TextWasChanged);


        public static readonly BindableProperty TextTransformProperty = BindableProperty.Create(nameof(TextTransform),
            typeof(TextTransform),
            typeof(SkiaLabel),
            TextTransform.None,
            propertyChanged: NeedUpdateFont);

        public TextTransform TextTransform
        {
            get { return (TextTransform)GetValue(TextTransformProperty); }
            set { SetValue(TextTransformProperty, value); }
        }

        protected virtual void OnTextChanged()
        {
            if (_selectionLength > 0)
                ClearSelection();
            InvalidateText();
        }

        public virtual void InvalidateText()
        {
            if (IsDisposed || IsDisposing)
                return;

            GliphsInvalidated = true;
            NeedSetText = true;

            InvalidateMeasure();
        }

        protected bool NeedSetText { get; set; }

        private const string Splitter = " ";

        const char SpaceChar = ' ';

        /// <summary>
        /// Builds the text to draw from Text: applies Format, TextTransform and similar settings.
        /// </summary>
        protected virtual void SetTextInternal()
        {
            if (IsDisposed || IsDisposing)
                return;

            var text = string.Empty;
            if (!string.IsNullOrEmpty(Format))
            {
                text = string.Format(Format, Text);
            }
            else
            {
                text = Text;
            }

            if (text != null)
            {
                switch (TextTransform)
                {
                    case TextTransform.Uppercase:
                        TextInternal = text.ToUpper();
                        break;

                    case TextTransform.Lowercase:
                        TextInternal = text.ToLower();
                        break;

                    case TextTransform.Titlecase:
                        TextInternal = text.ToTitleCase(SpaceChar.ToString(), false);
                        break;

                    case TextTransform.Phrasecase:
                        TextInternal = text.ToPhraseCase(true);
                        break;

                    default:
                        TextInternal = text;
                        break;
                }
            }
            else
            {
                TextInternal = string.Empty;
            }
        }

        private string _textInternal;
        protected string TextInternal
        {
            get => _textInternal;
            set
            {
                if (_textInternal != value)
                {
                    _textInternal = value;
                    OnTextInternalChanged();
                }
            }
        }

        protected virtual void OnTextInternalChanged()
        {
            NotifyAccessibility();
        }

        /// <summary>
        /// Class-wide opt-in: set to <see cref="DrawnUi.Models.Aria.RoleText"/> once at startup and every label without an
        /// explicit <see cref="SkiaControl.AccessibilityRole"/> is read by screen readers. Unset by default.
        /// </summary>
        public static string? DefaultAccessibilityRole;

        protected override string? GetDefaultAccessibilityRole() => DefaultAccessibilityRole;

        /// <summary>What a screen reader reads: the spans' text joined when the label is made of spans, else its text.</summary>
        protected override string? DefaultAccessibilityLabel() =>
            Spans.Count > 0 ? string.Concat(Spans.Select(span => span.Text)) : TextInternal;

        public static readonly BindableProperty FallbackCharacterProperty = BindableProperty.Create(
            nameof(FallbackCharacter),
            typeof(char),
            typeof(SkiaLabel),
            ' ', propertyChanged: NeedInvalidateMeasure);

        /// <summary>
        /// Character to show when glyph is not found in font
        /// </summary>
        public char FallbackCharacter
        {
            get { return (char)GetValue(FallbackCharacterProperty); }
            set { SetValue(FallbackCharacterProperty, value); }
        }

        public static readonly BindableProperty MonoForDigitsProperty = BindableProperty.Create(
            nameof(MonoForDigits), typeof(string), typeof(SkiaLabel),
            string.Empty, propertyChanged: NeedInvalidateMeasure);

        /// <summary>
        /// The character to be taken for its width when want digits to simulate Mono, for example "8", default is null.
        /// </summary>
        public string MonoForDigits
        {
            get { return (string)GetValue(MonoForDigitsProperty); }
            set { SetValue(MonoForDigitsProperty, value); }
        }

        public static readonly BindableProperty LineHeightUniformProperty = BindableProperty.Create(
            nameof(LineHeightUniform), typeof(bool), typeof(SkiaLabel),
            false, propertyChanged: NeedInvalidateMeasure);

        /// <summary>
        /// Draw every line with the tallest line's height. Default is false: each line is as tall as its own content,
        /// the largest ascent plus the largest descent of the fonts on it, as in browsers.
        /// </summary>
        public bool LineHeightUniform
        {
            get { return (bool)GetValue(LineHeightUniformProperty); }
            set { SetValue(LineHeightUniformProperty, value); }
        }

        public static readonly BindableProperty TextColorProperty = BindableProperty.Create(
            nameof(TextColor), typeof(Color), typeof(SkiaLabel),
            Colors.GreenYellow,
            propertyChanged: NeedDraw);

        /// <summary>
        /// Gets or sets the color used to display the text.
        /// </summary>
        /// <remarks>
        /// This property sets the default color for all text within the label.
        /// Individual spans can override this color for portions of text when using
        /// the Spans collection or FormattedText.
        /// 
        /// The default color is GreenYellow, which is easily visible during development.
        /// You should explicitly set this to your desired text color.
        /// 
        /// For gradient text, use the TextGradient property instead of or in conjunction with this property.
        /// </remarks>
        public Color TextColor
        {
            get { return (Color)GetValue(TextColorProperty); }
            set { SetValue(TextColorProperty, value); }
        }

        public static readonly BindableProperty StrokeColorProperty = BindableProperty.Create(
            nameof(StrokeColor),
            typeof(Color),
            typeof(SkiaLabel),
            Colors.Transparent,
            propertyChanged: NeedInvalidateMeasure);

        /// <summary>
        /// Gets or sets the color of the text outline stroke.
        /// </summary>
        /// <remarks>
        /// When set to a non-transparent color and used with a non-zero StrokeWidth,
        /// this creates an outline effect around the text. This can be used for:
        /// 
        /// - Creating outlined text for better visibility on variable backgrounds
        /// - Stylistic effects like outlined fonts
        /// - Creating text that stands out with contrasting outline
        /// 
        /// The default is Transparent, which means no outline is drawn.
        /// For the outline to be visible, both StrokeColor and StrokeWidth must be set.
        /// </remarks>
        public Color StrokeColor
        {
            get { return (Color)GetValue(StrokeColorProperty); }
            set { SetValue(StrokeColorProperty, value); }
        }

        public static readonly BindableProperty StrokeWidthProperty = BindableProperty.Create(
            nameof(StrokeWidth),
            typeof(double),
            typeof(SkiaLabel),
            1.0,
            propertyChanged: NeedInvalidateMeasure);

        public double StrokeWidth
        {
            get { return (double)GetValue(StrokeWidthProperty); }
            set { SetValue(StrokeWidthProperty, value); }
        }

        #region Drop Shadow

        /// <summary>
        /// Shadow parameters change the effects margin (cache surface, clip, dirty region), not
        /// only the pixels: refresh both.
        /// </summary>
        private static void NeedDrawShadow(BindableObject bindable, object oldvalue, object newvalue)
        {
            if (bindable is SkiaLabel label)
            {
                label.InvalidateEffectsMargin();
            }

            NeedDraw(bindable, oldvalue, newvalue);
        }

        /// <summary>
        /// The built-in drop shadow is a stroked copy of the glyphs (stroke width DropShadowSize*2,
        /// so DropShadowSize px beyond the glyph on every side) drawn at DropShadowOffsetX/Y.
        /// Measurement only reserves the band BELOW the text, so the shadow paints outside
        /// DrawingRect on the other sides (visibly on the left and top when the size exceeds the
        /// offset). Report that overflow so a cached label gets a surface, clip and dirty region
        /// big enough, like VisualEffects and shape Shadows already do.
        /// </summary>
        protected override Thickness ComputeEffectsMargin(float scale)
        {
            var margin = base.ComputeEffectsMargin(scale);

            // glyph ink beyond the ascent/descent line box (see UpdateFontMetrics), already in pixels
            var left = Math.Max(margin.Left, Math.Ceiling(_inkOverhangLeft));
            var top = Math.Max(margin.Top, Math.Ceiling(_glyphOvershootTop));
            var right = Math.Max(margin.Right, Math.Ceiling(_inkOverhangRight));
            var bottom = Math.Max(margin.Bottom, Math.Ceiling(_glyphOvershootBottom));

            if (DropShadowSize > 0 && DropShadowColor != null && DropShadowColor.Alpha != 0)
            {
                var size = DropShadowSize * scale;
                var offsetX = DropShadowOffsetX * scale;
                var offsetY = DropShadowOffsetY * scale;

                left = Math.Max(left, Math.Max(0, size - offsetX));
                top = Math.Max(top, Math.Max(0, size - offsetY));
                right = Math.Max(right, Math.Max(0, size + offsetX));
                bottom = Math.Max(bottom, Math.Max(0, size + offsetY));
            }

            if (left == 0 && top == 0 && right == 0 && bottom == 0)
                return Thickness.Zero;

            return new Thickness(left, top, right, bottom);
        }

        public static readonly BindableProperty DropShadowColorProperty = BindableProperty.Create(
            nameof(DropShadowColor),
            typeof(Color),
            typeof(SkiaLabel),
            Colors.Transparent,
            propertyChanged: NeedDrawShadow);

        public Color DropShadowColor
        {
            get { return (Color)GetValue(DropShadowColorProperty); }
            set { SetValue(DropShadowColorProperty, value); }
        }

        public static readonly BindableProperty DropShadowSizeProperty = BindableProperty.Create(
            nameof(DropShadowSize),
            typeof(double),
            typeof(SkiaLabel),
            2.0,
            propertyChanged: NeedDrawShadow);

        public double DropShadowSize
        {
            get { return (double)GetValue(DropShadowSizeProperty); }
            set { SetValue(DropShadowSizeProperty, value); }
        }

        public static readonly BindableProperty DropShadowOffsetYProperty = BindableProperty.Create(
            nameof(DropShadowOffsetY),
            typeof(double),
            typeof(SkiaLabel),
            2.0,
            propertyChanged: NeedDrawShadow);


        public double DropShadowOffsetY
        {
            get { return (double)GetValue(DropShadowOffsetYProperty); }
            set { SetValue(DropShadowOffsetYProperty, value); }
        }

        public static readonly BindableProperty DropShadowOffsetXProperty = BindableProperty.Create(
            nameof(DropShadowOffsetX),
            typeof(double),
            typeof(SkiaLabel),
            2.0,
            propertyChanged: NeedDrawShadow);

        /// <summary>
        /// To make DropShadow act like shadow
        /// </summary>
        public double DropShadowOffsetX
        {
            get { return (double)GetValue(DropShadowOffsetXProperty); }
            set { SetValue(DropShadowOffsetXProperty, value); }
        }

        #endregion

        public static readonly BindableProperty FontSizeProperty = BindableProperty.Create(
            nameof(FontSize),
            typeof(double),
            typeof(SkiaLabel),
            12.0,
            propertyChanged: NeedUpdateFont);

        /// <summary>
        /// Gets or sets the font size in device-independent units.
        /// </summary>
        /// <remarks>
        /// Font size determines the height of the text in device-independent units:
        /// 
        /// - Default is 12.0 units
        /// - Larger values make text bigger
        /// - Smaller values make text smaller
        /// 
        /// In XAML, you can use named font sizes by setting this property to "Small", "Medium", 
        /// "Large", etc. The FontSizeConverter will convert these to appropriate numeric values.
        /// 
        /// AutoSize starts from this value, see <see cref="AutoSize"/>.
        /// 
        /// For best rendering quality, especially with small text, consider using integer values.
        /// </remarks>
        [System.ComponentModel.TypeConverter(typeof(FontSizeConverter))]
        public double FontSize
        {
            get { return (double)GetValue(FontSizeProperty); }
            set { SetValue(FontSizeProperty, value); }
        }


        //public static readonly BindableProperty RotateLayoutParametersProperty = BindableProperty.Create(
        //    nameof(RotateLayoutParameters),
        //    typeof(bool),
        //    typeof(SkiaLabel),
        //    false,
        //    propertyChanged: NeedInvalidateMeasure);

        //public bool RotateLayoutParameters
        //{
        //    get { return (bool)GetValue(RotateLayoutParametersProperty); }
        //    set { SetValue(RotateLayoutParametersProperty, value); }
        //}


        #region GRADIENT

        /// <summary>
        /// The gradient the glyphs are painted with. <see cref="SkiaControl.FillGradient"/> goes to one place: the text of a
        /// label without a background, the background of a label that paints one (<see cref="SkiaControl.BackgroundColor"/>
        /// or a solid <see cref="SkiaControl.Background"/>), whose text then keeps <see cref="TextColor"/>.
        /// </summary>
        protected SkiaGradient TextFillGradient
        {
            get
            {
                var gradient = FillGradient;
                if (gradient == null)
                    return null;

                var color = Background is SolidColorBrush { Color: not null } solid ? solid.Color : BackgroundColor;
                return color != null && color.Alpha > 0 ? null : gradient;
            }
        }

        public static readonly BindableProperty GradientByLinesProperty = BindableProperty.Create(
            nameof(GradientByLines),
            typeof(bool),
            typeof(SkiaLabel),
            true,
            propertyChanged: NeedDraw);

        public bool GradientByLines
        {
            get { return (bool)GetValue(GradientByLinesProperty); }
            set { SetValue(GradientByLinesProperty, value); }
        }


        public static readonly BindableProperty StrokeGradientProperty = BindableProperty.Create(
            nameof(StrokeGradient),
            typeof(SkiaGradient),
            typeof(SkiaLabel),
            null,
            propertyChanged: StrokeGradientPropertyChanged);

        public SkiaGradient StrokeGradient
        {
            get { return (SkiaGradient)GetValue(StrokeGradientProperty); }
            set { SetValue(StrokeGradientProperty, value); }
        }


        private static void StrokeGradientPropertyChanged(BindableObject bindable, object oldvalue, object newvalue)
        {
            if (bindable is SkiaControl skiaControl)
            {
                if (oldvalue is SkiaGradient skiaGradientOld)
                {
                    skiaGradientOld.Parent = null;
                    skiaGradientOld.BindingContext = null;
                }

                if (newvalue is SkiaGradient skiaGradient)
                {
                    skiaGradient.Parent = skiaControl;
                    skiaGradient.BindingContext = skiaControl.BindingContext;
                }

                skiaControl.Update();
            }
        }

        #endregion

        #endregion

        #region GESTURES

        /// <summary>
        /// Enter, Space or a screen reader's activation: a label whose whole text is a link follows it, wherever the text
        /// lies in the label's box. Any other label is tapped as every control.
        /// </summary>
        public override void OnAccessibilityActivated()
        {
            var texts = Spans.Where(span => !string.IsNullOrWhiteSpace(span.Text)).ToList();
            if (texts.Count > 0 && texts.All(span => span.HasTapHandler))
                OnSpanTapped(texts[0]);
            else
                base.OnAccessibilityActivated();
        }

        /// <summary>
        /// Return null if you wish not to consume
        /// </summary>
        /// <param name="span"></param>
        /// <returns></returns>
        public virtual ISkiaGestureListener OnSpanTapped(TextSpan span)
        {
            span.FireTap();
            return this;
        }

        /// <summary>
        /// A selectable label (<see cref="AccessibilityTextSelectable"/>) takes the canvas focus while text is selected and
        /// drops the selection when the focus moves elsewhere; other labels keep the base behavior.
        /// </summary>
        public override bool SetFrameworkFocus(bool focus)
        {
            if (!AccessibilityTextSelectable)
                return base.SetFrameworkFocus(focus);

            if (!focus)
                ClearSelection();
            AttachSelectionKeys(focus);
            return true;
        }

        public override ISkiaGestureListener ProcessGestures(SkiaGesturesParameters args,
            GestureEventProcessingInfo apply)
        {
            if (AccessibilityTextSelectable)
            {
                var consumed = ProcessTextSelection(args, apply);
                if (consumed != null)
                    return consumed;
            }

            if (args.Type == TouchActionResult.Tapped)
            {
                //apply transfroms
                var thisOffset = TranslateInputCoords(apply.ChildOffset, true);
                //Use the entry-mapped MappedLocation (already transformed into this control's space
                //through any parent transforms) rather than the raw args.Event.Location, so span (link)
                //hit-testing works when the label is inside a scaled/rotated/flipped/virtualized parent
                //- e.g. an inverted chat list.
                var x = apply.MappedLocation.X + thisOffset.X;
                var y = apply.MappedLocation.Y + thisOffset.Y;

                foreach (var span in Spans.ToList())
                {
                    if (span.HasTapHandler)
                    {
                        if (span.HitIsInside(x, y))
                        {
                            //Ripple point in points relative to the control, derived from the same
                            //mapped coords so it lands under the finger even with parent transforms.
                            var insideX = x / RenderingScale - X;
                            var insideY = y / RenderingScale - Y;
                            if (IsPrimaryPointer(args))
                                PlayRippleAnimation(TouchEffectColor, insideX, insideY);

                            return OnSpanTapped(span);
                        }
                    }
                }
            }

            return base.ProcessGestures(args, apply);
        }

        #endregion

        #region TEXT SELECTION

        public static readonly BindableProperty AccessibilityTextSelectableProperty = BindableProperty.Create(
            nameof(AccessibilityTextSelectable),
            typeof(bool),
            typeof(SkiaLabel),
            false,
            propertyChanged: (b, o, n) =>
            {
                if (b is not SkiaLabel label)
                    return;
                if ((bool)n)
                {
                    label.NeedsGlyphPositions = true; // caret-precise hit testing and highlight
                    label.InvalidateText();
                }
                else
                {
                    label.ClearSelection();
                }
            });

        /// <summary>
        /// The text can be selected and copied, as DrawnUi.React's property of the same name. Mouse: drag, double click
        /// for a word. Touch: long press picks a word, keep the finger down and drag to extend, a Copy button appears.
        /// Ctrl+C (Cmd+C) copies and Ctrl+A selects all while the label holds the selection; a click elsewhere drops it.
        /// The label takes the pointer for this, so a mouse press on it no longer reaches controls under it.
        /// Off by default and free when off. Copying goes through <see cref="Super.SetClipboardText"/>.
        /// </summary>
        public bool AccessibilityTextSelectable
        {
            get => (bool)GetValue(AccessibilityTextSelectableProperty);
            set => SetValue(AccessibilityTextSelectableProperty, value);
        }

        /// <summary>
        /// Highlight drawn over selected text.
        /// </summary>
        public static SKColor TextSelectionColor = new(13, 110, 253, 90);

        /// <summary>
        /// Caption of the Copy button shown over a touch selection.
        /// </summary>
        public static string CopyButtonText = "Copy";

        int _selectionStart;
        int _selectionLength;
        int _anchorStart;
        int _anchorEnd;
        bool _selecting;
        bool _touchSelection;
        bool _copyPressed;
        bool _selectionKeysAttached;
        long _lastClickMs;
        SKPoint _lastClickPoint;
        SKRect _copyButton;
        SKPoint _linesOrigin;
        TextLine[] _mappedLines;
        string _selectionSource = string.Empty;
        int[] _lineStarts = Array.Empty<int>();
        SKPaint _selectionPaint;

        /// <summary>
        /// Start of the selection in <see cref="SelectedText"/>'s source: the label's text when the lines are taken
        /// from it verbatim, else the drawn lines (markdown, spans) joined.
        /// </summary>
        public int SelectionStart => _selectionStart;

        /// <summary>
        /// Length of the selection, 0 when nothing is selected.
        /// </summary>
        public int SelectionLength => _selectionLength;

        /// <summary>
        /// The selected text, empty when nothing is selected.
        /// </summary>
        public string SelectedText
        {
            get
            {
                if (_selectionLength <= 0)
                    return string.Empty;
                EnsureSelectionMap();
                var start = Math.Clamp(_selectionStart, 0, _selectionSource.Length);
                var length = Math.Clamp(_selectionLength, 0, _selectionSource.Length - start);
                return _selectionSource.Substring(start, length);
            }
        }

        /// <summary>
        /// Selects a range of the text (see <see cref="SelectionStart"/> for what the indexes count).
        /// </summary>
        public void Select(int start, int length)
        {
            EnsureSelectionMap();
            start = Math.Clamp(start, 0, _selectionSource.Length);
            length = Math.Clamp(length, 0, _selectionSource.Length - start);
            if (start == _selectionStart && length == _selectionLength)
                return;
            _selectionStart = start;
            _selectionLength = length;
            Update();
        }

        /// <summary>
        /// Selects all of the text.
        /// </summary>
        public void SelectAll()
        {
            EnsureSelectionMap();
            Select(0, _selectionSource.Length);
        }

        /// <summary>
        /// Drops the selection.
        /// </summary>
        public void ClearSelection()
        {
            _selecting = false;
            _copyPressed = false;
            if (_selectionLength == 0 && !_touchSelection)
                return;
            _selectionLength = 0;
            _touchSelection = false;
            Update();
        }

        /// <summary>
        /// The app showed its own context menu for a touch selection: the drawn Copy button steps aside, the selection stays.
        /// </summary>
        internal void HideCopyButton()
        {
            if (!_touchSelection)
                return;
            _touchSelection = false;
            _copyButton = SKRect.Empty;
            Update();
        }

        /// <summary>
        /// Puts the selected text on the clipboard through <see cref="Super.SetClipboardText"/>. False when nothing is selected.
        /// </summary>
        public bool CopySelection()
        {
            var text = SelectedText;
            if (string.IsNullOrEmpty(text))
                return false;
            Super.SetClipboardText?.Invoke(text);
            return true;
        }

        void AttachSelectionKeys(bool attach)
        {
            if (attach == _selectionKeysAttached)
                return;
            _selectionKeysAttached = attach;
            if (attach)
                KeyboardManager.KeyDown += OnSelectionKeyDown;
            else
                KeyboardManager.KeyDown -= OnSelectionKeyDown;
        }

        void OnSelectionKeyDown(object sender, InputKey key)
        {
            // Ctrl+C in a page input or a native text field is that field's copy, not this selection's
            if (KeyboardManager.IsKeyForOtherElement)
                return;
            // a drag selected several labels: the page copies all of them
            if (Superview?.OwnsTextSelectionKeys == true)
                return;
            if (!KeyboardManager.IsControlPressed && !KeyboardManager.IsMetaPressed)
                return;
            if (key == InputKey.KeyC)
                CopySelection();
            else if (key == InputKey.KeyA)
                SelectAll();
        }

        void ClaimSelectionFocus()
        {
            Superview?.ReportFocus(this, this);
            AttachSelectionKeys(true);
        }

        /// <summary>
        /// Maps the drawn lines onto a source string: the label's text when every line is found in it in order (spaces
        /// dropped at wraps are then copied too), else the lines joined, a new line between paragraphs.
        /// </summary>
        void EnsureSelectionMap()
        {
            var lines = Lines;
            if (ReferenceEquals(lines, _mappedLines) && lines != null)
                return;
            _mappedLines = lines;
            if (lines == null || lines.Length == 0)
            {
                _lineStarts = Array.Empty<int>();
                _selectionSource = string.Empty;
                return;
            }

            var starts = new int[lines.Length];
            var source = TextInternal ?? string.Empty;
            var position = 0;
            var verbatim = true;
            for (var i = 0; i < lines.Length; i++)
            {
                var value = lines[i].Value ?? string.Empty;
                var at = source.IndexOf(value, position, StringComparison.Ordinal);
                if (at < 0)
                {
                    verbatim = false;
                    break;
                }
                starts[i] = at;
                position = at + value.Length;
            }

            if (!verbatim)
            {
                var sb = new StringBuilder();
                for (var i = 0; i < lines.Length; i++)
                {
                    if (i > 0)
                        sb.Append(lines[i].IsNewParagraph ? "\n" : "");
                    starts[i] = sb.Length;
                    sb.Append(lines[i].Value);
                }
                source = sb.ToString();
            }

            _lineStarts = starts;
            _selectionSource = source;
        }

        /// <summary>
        /// X of the caret slot <paramref name="slot"/> in a line, relative to the line's left edge.
        /// </summary>
        static float SlotX(TextLine line, LineGlyph[] glyphs, int slot)
            => line.Carets != null ? line.CaretX(slot) : slot < glyphs.Length ? glyphs[slot].Position : line.Width;

        /// <summary>
        /// Text index under a point given in the space the lines were drawn in.
        /// </summary>
        int IndexAt(SKPoint point)
        {
            EnsureSelectionMap();
            var lines = Lines;
            if (lines == null || lines.Length == 0)
                return 0;

            var lineIndex = lines.Length - 1;
            for (var i = 0; i < lines.Length; i++)
            {
                if (point.Y <= lines[i].Bounds.Bottom)
                {
                    lineIndex = i;
                    break;
                }
            }

            var line = lines[lineIndex];
            var x = point.X - line.Bounds.Left;
            if (line.Carets != null)
                return _lineStarts[lineIndex] + line.NearestStop(x);
            var glyphs = GetLineGlyphs(line);
            var slots = Math.Min(glyphs.Length, (line.Value ?? string.Empty).Length);
            var best = 0;
            var bestDistance = float.MaxValue;
            for (var slot = 0; slot <= slots; slot++)
            {
                var distance = Math.Abs(SlotX(line, glyphs, slot) - x);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = slot;
                }
            }

            return _lineStarts[lineIndex] + best;
        }

        (int Start, int End) WordAt(int index)
        {
            EnsureSelectionMap();
            var text = _selectionSource;
            if (text.Length == 0)
                return (0, 0);
            index = Math.Clamp(index, 0, text.Length - 1);
            bool IsWord(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '\'';
            if (!IsWord(text[index]) && index > 0 && IsWord(text[index - 1]))
                index--;
            if (!IsWord(text[index]))
                return (index, index + 1);
            var start = index;
            while (start > 0 && IsWord(text[start - 1]))
                start--;
            var end = index + 1;
            while (end < text.Length && IsWord(text[end]))
                end++;
            return (start, end);
        }

        /// <summary>
        /// The gesture point in the space the lines were drawn in.
        /// </summary>
        SKPoint SelectionPoint(GestureEventProcessingInfo apply)
        {
            var offset = TranslateInputCoords(apply.ChildOffset, true);
            return new SKPoint(apply.MappedLocation.X + offset.X - DrawingRect.Left + _linesOrigin.X,
                apply.MappedLocation.Y + offset.Y - DrawingRect.Top + _linesOrigin.Y);
        }

        /// <summary>Text index under a canvas point (pixels), for a selection that a page drag makes across labels.</summary>
        internal int TextIndexAtCanvas(SKPoint point)
        {
            var r = GetAccessibilityPixelRect();
            if (r.IsEmpty)
                return 0;
            return IndexAt(new SKPoint(point.X - r.Left + _linesOrigin.X, point.Y - r.Top + _linesOrigin.Y));
        }

        /// <summary>Length of the text a selection counts in (see <see cref="SelectionStart"/>).</summary>
        internal int SelectableLength
        {
            get
            {
                EnsureSelectionMap();
                return _selectionSource.Length;
            }
        }

        void SelectBetween(int index)
        {
            var start = Math.Min(_anchorStart, index);
            var end = Math.Max(_anchorEnd, index);
            Select(start, end - start);
        }

        /// <summary>The press on the drawn Copy button ended: on the button, the selection is copied and dropped.</summary>
        void CopyButtonReleased(SKPoint point)
        {
            _copyPressed = false;
            if (!_copyButton.Contains(point))
                return;
            CopySelection();
            ClearSelection();
        }

        /// <summary>
        /// Pointer handling of <see cref="AccessibilityTextSelectable"/>; null lets the gesture go on as usual.
        /// </summary>
        protected virtual ISkiaGestureListener ProcessTextSelection(SkiaGesturesParameters args, GestureEventProcessingInfo apply)
        {
            var point = SelectionPoint(apply);
            var mouse = args.Event?.Pointer?.DeviceType == PointerDeviceType.Mouse;

            switch (args.Type)
            {
                case TouchActionResult.Down:
                    if (_touchSelection && _selectionLength > 0 && _copyButton.Contains(point))
                    {
                        _copyPressed = true;
                        return this;
                    }

                    if (!mouse)
                        return null; // touch: a long press selects, a drag keeps scrolling

                    // only the main button selects: a right click keeps the selection for its context menu
                    if (args.Event.Pointer is { Button: not AppoMobi.Gestures.MouseButton.Left })
                        return _selectionLength > 0 ? this : null;

                    var index = IndexAt(point);
                    // when the click happened (stamped at arrival), not when a frame got to process it
                    var now = args.Event.Timestamp.Ticks / TimeSpan.TicksPerMillisecond;
                    var second = now - _lastClickMs < 450
                                 && SKPoint.Distance(point, _lastClickPoint) < 8 * RenderingScale;
                    _lastClickMs = second ? 0 : now;
                    _lastClickPoint = point;
                    (_anchorStart, _anchorEnd) = second ? WordAt(index) : (index, index);
                    _touchSelection = false;
                    _selecting = true;
                    Select(_anchorStart, _anchorEnd - _anchorStart);
                    ClaimSelectionFocus();
                    return this;

                case TouchActionResult.LongPressing:
                    if (mouse)
                        return _selecting ? this : null;
                    var pressed = IndexAt(point);
                    // a long press on the selection keeps it, for the context menu that follows
                    if (_selectionLength > 0 && pressed >= _selectionStart && pressed < _selectionStart + _selectionLength)
                    {
                        (_anchorStart, _anchorEnd) = (_selectionStart, _selectionStart + _selectionLength);
                        _touchSelection = true;
                        _selecting = true;
                        ClaimSelectionFocus();
                        Update();
                        return this;
                    }
                    (_anchorStart, _anchorEnd) = WordAt(pressed);
                    _touchSelection = true;
                    _selecting = true;
                    Select(_anchorStart, _anchorEnd - _anchorStart);
                    ClaimSelectionFocus();
                    return this;

                case TouchActionResult.Panning:
                    if (!_selecting)
                        return null;
                    SelectBetween(IndexAt(point));
                    return this;

                case TouchActionResult.Up:
                    if (_copyPressed)
                    {
                        CopyButtonReleased(point);
                        return this;
                    }

                    if (_selecting)
                    {
                        _selecting = false;
                        return this;
                    }
                    return null;

                case TouchActionResult.Tapped:
                    // heads differ on whether the tap or the release comes first (Blazor: the tap): the first copies
                    if (_copyPressed)
                    {
                        CopyButtonReleased(point);
                        return this;
                    }
                    if (_selectionLength <= 0)
                        return null; // nothing selected: span links still get their tap
                    if (!mouse)
                        ClearSelection(); // a tap drops a touch selection
                    // a click that selected (double click) is ours: unconsumed, the canvas would read it as a tap on
                    // empty space and take the focus, and with it the selection
                    return this;
            }

            return null;
        }

        /// <summary>
        /// Draws the selection over the lines just drawn, and the Copy button of a touch selection.
        /// </summary>
        protected virtual void DrawTextSelection(DrawingContext ctx)
        {
            EnsureSelectionMap();
            var lines = Lines;
            if (lines == null || _lineStarts.Length != lines.Length)
                return;

            _selectionPaint ??= new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };
            _selectionPaint.Color = TextSelectionColor;

            var canvas = ctx.Context.Canvas;
            var start = _selectionStart;
            var end = _selectionStart + _selectionLength;
            var first = SKRect.Empty;
            var last = SKRect.Empty;

            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                var lineStart = _lineStarts[i];
                var lineEnd = lineStart + (line.Value ?? string.Empty).Length;
                var a = Math.Max(start, lineStart);
                var b = Math.Min(end, lineEnd);
                var continues = end > lineEnd && i < lines.Length - 1;
                if (a > b || a == b && !continues)
                    continue;

                SKRect rect;
                if (line.Carets != null)
                {
                    // right-to-left text: the selected characters' boxes, two blocks across a direction change
                    rect = SKRect.Empty;
                    foreach (var box in line.Boxes(a - lineStart, b - lineStart))
                    {
                        var block = new SKRect(line.Bounds.Left + box.Left, line.Bounds.Top, line.Bounds.Left + box.Right,
                            line.Bounds.Bottom);
                        canvas.DrawRect(block, _selectionPaint);
                        rect = rect.IsEmpty ? block : SKRect.Union(rect, block);
                    }
                    if (rect.IsEmpty)
                        continue;
                }
                else
                {
                    var glyphs = GetLineGlyphs(line);
                    var x0 = SlotX(line, glyphs, a - lineStart);
                    var x1 = continues && b == lineEnd ? line.Width : SlotX(line, glyphs, b - lineStart);
                    rect = new SKRect(line.Bounds.Left + x0, line.Bounds.Top, line.Bounds.Left + Math.Max(x1, x0 + ctx.Scale),
                        line.Bounds.Bottom);
                    canvas.DrawRect(rect, _selectionPaint);
                }

                if (first.IsEmpty)
                    first = rect;
                last = rect;
            }

            _copyButton = SKRect.Empty;
            if (!_touchSelection || first.IsEmpty)
                return;

            // Copy button inside the label (its cache clips and its hit box is the label): above the selection, else below
            // it, else beside it on the same line, overlapping only when none fits
            var font = FontDefault;
            var fontSize = font.Size;
            font.Size = 14 * ctx.Scale;
            var textWidth = font.MeasureText(CopyButtonText);
            var height = 32 * ctx.Scale;
            var width = textWidth + 28 * ctx.Scale;
            var gap = 6 * ctx.Scale;
            var bounds = ctx.Destination;
            var centered = Math.Clamp(first.MidX - width / 2, bounds.Left, Math.Max(bounds.Left, bounds.Right - width));
            var middle = Math.Clamp(first.MidY - height / 2, bounds.Top, Math.Max(bounds.Top, bounds.Bottom - height));
            if (first.Top - gap - height >= bounds.Top)
                _copyButton = SKRect.Create(centered, first.Top - gap - height, width, height);
            else if (last.Bottom + gap + height <= bounds.Bottom)
                _copyButton = SKRect.Create(centered, last.Bottom + gap, width, height);
            else if (first.Right + gap + width <= bounds.Right)
                _copyButton = SKRect.Create(first.Right + gap, middle, width, height);
            else if (first.Left - gap - width >= bounds.Left)
                _copyButton = SKRect.Create(first.Left - gap - width, middle, width, height);
            else
                _copyButton = SKRect.Create(centered, Math.Max(bounds.Top, bounds.Bottom - height), width, height);

            _selectionPaint.Color = new SKColor(33, 37, 41, 235);
            canvas.DrawRoundRect(_copyButton, height / 2, height / 2, _selectionPaint);
            _selectionPaint.Color = SKColors.White;
            canvas.DrawText(CopyButtonText, _copyButton.MidX - textWidth / 2,
                _copyButton.MidY - (font.Metrics.Ascent + font.Metrics.Descent) / 2, SKTextAlign.Left, font, _selectionPaint);
            font.Size = fontSize;
        }

        /// <summary>
        /// The glyphs of a drawn line with line-relative X, one slot per UTF-16 code unit, so a slot index is a text index
        /// within the line. A single span of one-unit glyphs is returned as is.
        /// </summary>
        public static LineGlyph[] GetLineGlyphs(TextLine line)
        {
            if (line?.Spans == null || line.Spans.Count == 0)
                return Array.Empty<LineGlyph>();

            if (line.Carets != null)
            {
                // spans are in visual order here: slots come from the logical caret boxes
                var text = line.Value ?? string.Empty;
                var slots = new LineGlyph[line.Carets.Length];
                for (var i = 0; i < slots.Length; i++)
                {
                    slots[i] = new LineGlyph
                    {
                        Source = text,
                        StartIndex = i,
                        Length = 1,
                        Symbol = i < text.Length ? text[i] : 0,
                        IsAvailable = true,
                        Position = line.Carets[i].Left,
                        Width = line.Carets[i].Advance,
                    };
                }
                return slots;
            }

            if (line.Spans.Count == 1)
            {
                var only = line.Spans[0].Glyphs ?? Array.Empty<LineGlyph>();
                var simple = true;
                for (var i = 0; i < only.Length; i++)
                {
                    if (only[i].Length > 1)
                    {
                        simple = false;
                        break;
                    }
                }
                if (simple)
                    return only;
            }

            var result = new List<LineGlyph>();
            var spanOffsetX = 0f;
            foreach (var span in line.Spans)
            {
                var glyphs = span.Glyphs;
                if (glyphs != null)
                {
                    foreach (var g in glyphs)
                    {
                        var abs = LineGlyph.Move(g, spanOffsetX + g.Position);
                        var units = Math.Max(1, g.Length);
                        for (var u = 0; u < units; u++)
                            result.Add(abs);
                    }
                }
                spanOffsetX += span.Size.Width;
            }

            return result.ToArray();
        }

        #endregion
    }
}
