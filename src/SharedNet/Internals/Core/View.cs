using DrawnUi.Views;

namespace DrawnUi.Draw
{
    public class Element : DrawnUi.Draw.BindableObject
    {
        public virtual Element Parent { get; set; }

        protected virtual void OnParentSet()
        {
        }

        protected virtual void OnChildRemoved(Element child, int oldLogicalIndex)
        {
        }

        protected virtual void OnChildAdded(Element child)
        {
        }
    }

    public class View : Element, DrawnUi.Draw.IView
    {
        public object Handler { get; set; }

        public event EventHandler SizeChanged;

        /// <summary>
        /// WPF: false keeps the control and its children from taking input. The other heads only store the value:
        /// switch input off there with RespondsToGestures or InputTransparent.
        /// </summary>
        public bool IsEnabled
        {
            get;
            set
            {
                if (value == field)
                {
                    return;
                }

                field = value;
                OnPropertyChanged();
            }
        } = true;

        public IList<object> Effects { get; } = new List<object>();

        public IList<object> Behaviors { get; } = new List<object>();

        public new virtual bool IsVisible
        {
            get;
            set
            {
                if (value == field)
                {
                    return;
                }

                field = value;
                OnPropertyChanged();
            }
        } = true;

        public virtual bool InputTransparent
        {
            get;
            set
            {
                if (value == field)
                {
                    return;
                }

                field = value;
                OnPropertyChanged();
            }
        }

        public virtual bool IsClippedToBounds { get; set; }


        public static readonly BindableProperty TranslationXProperty = BindableProperty.Create(nameof(TranslationX),
            typeof(double), typeof(SkiaControl),
            0.0, propertyChanged: (b, o, n) => { if (b is View c) c._translationX = (double)n; });

        // read on every draw: the value is kept here too (a bindable read is a lookup)
        double _translationX = 0.0;
        public double TranslationX
        {
            get { return _translationX; }
            set
            {
                SetValue(TranslationXProperty, value);
            }
        }

        public static readonly BindableProperty TranslationYProperty = BindableProperty.Create(nameof(TranslationY),
            typeof(double), typeof(SkiaControl),
            0.0, propertyChanged: (b, o, n) => { if (b is View c) c._translationY = (double)n; });

        // read on every draw: the value is kept here too (a bindable read is a lookup)
        double _translationY = 0.0;
        public double TranslationY
        {
            get { return _translationY; }
            set { SetValue(TranslationYProperty, value); }
        }

        public static readonly BindableProperty ZIndexProperty = BindableProperty.Create(nameof(ZIndex),
            typeof(int), typeof(SkiaControl),
            0);

        public int ZIndex
        {
            get { return (int)GetValue(ZIndexProperty); }
            set { SetValue(ZIndexProperty, value); }
        }

        public static readonly BindableProperty OpacityProperty = BindableProperty.Create(nameof(Opacity),
            typeof(double), typeof(SkiaControl),
            1.0, propertyChanged: (b, o, n) => { if (b is View c) c._opacity = (double)n; });

        // read on every draw: the value is kept here too (a bindable read is a lookup)
        double _opacity = 1.0;
        /// <summary>
        /// This is used after RenderingObject is created along with other transforms like translation etc, so it's fast to be applied over a cached drawing result.
        /// </summary>
        public double Opacity
        {
            get { return _opacity; }
            set { SetValue(OpacityProperty, value); }
        }

        public static readonly BindableProperty RotationProperty = BindableProperty.Create(nameof(Rotation),
            typeof(double), typeof(SkiaControl),
            0.0, propertyChanged: (b, o, n) => { if (b is View c) c._rotation = (double)n; });

        // read on every draw: the value is kept here too (a bindable read is a lookup)
        double _rotation = 0.0;

        /// <summary>
        /// Rotation in degrees around AnchorX / AnchorY. Bindable, so a change repaints the control like the other transforms.
        /// </summary>
        public virtual double Rotation
        {
            get { return _rotation; }
            set { SetValue(RotationProperty, value); }
        }

        public static readonly BindableProperty RotationXProperty = BindableProperty.Create(nameof(RotationX),
            typeof(double), typeof(SkiaControl),
            0.0, propertyChanged: (b, o, n) => { if (b is View c) c._rotationX = (double)n; });

        // read on every draw: the value is kept here too (a bindable read is a lookup)
        double _rotationX = 0.0;
        public double RotationX
        {
            get { return _rotationX; }
            set
            {
                SetValue(RotationXProperty, value);
            }
        }

        public static readonly BindableProperty RotationYProperty = BindableProperty.Create(nameof(RotationY),
            typeof(double), typeof(SkiaControl),
            0.0, propertyChanged: (b, o, n) => { if (b is View c) c._rotationY = (double)n; });

        // read on every draw: the value is kept here too (a bindable read is a lookup)
        double _rotationY = 0.0;
        public double RotationY
        {
            get { return _rotationY; }
            set { SetValue(RotationYProperty, value); }
        }

        public static readonly BindableProperty AnchorXProperty = BindableProperty.Create(nameof(AnchorX),
            typeof(double), typeof(SkiaControl),
            0.5);
        public double AnchorX
        {
            get { return (double)GetValue(AnchorXProperty); }
            set
            {
                SetValue(AnchorXProperty, value);
            }
        }

        public static readonly BindableProperty AnchorYProperty = BindableProperty.Create(nameof(AnchorY),
            typeof(double), typeof(SkiaControl),
            0.5);
        public double AnchorY
        {
            get { return (double)GetValue(AnchorYProperty); }
            set { SetValue(AnchorYProperty, value); }
        }

        public static readonly BindableProperty ScaleXProperty = BindableProperty.Create(nameof(ScaleX),
            typeof(double), typeof(SkiaControl),
            1.0, propertyChanged: (b, o, n) => { if (b is View c) c._scaleX = (double)n; });

        // read on every draw: the value is kept here too (a bindable read is a lookup)
        double _scaleX = 1.0;
        public double ScaleX
        {
            get { return _scaleX; }
            set
            {
                SetValue(ScaleXProperty, value);
            }
        }

        public static readonly BindableProperty ScaleYProperty = BindableProperty.Create(nameof(ScaleY),
            typeof(double), typeof(SkiaControl),
            1.0, propertyChanged: (b, o, n) => { if (b is View c) c._scaleY = (double)n; });

        // read on every draw: the value is kept here too (a bindable read is a lookup)
        double _scaleY = 1.0;
        public double ScaleY
        {
            get { return _scaleY; }
            set { SetValue(ScaleYProperty, value); }
        }

        public static readonly BindableProperty WidthRequestProperty = BindableProperty.Create(nameof(WidthRequest),
            typeof(double), typeof(SkiaControl),
            -1.0);
        public double WidthRequest
        {
            get { return (double)GetValue(WidthRequestProperty); }
            set { SetValue(WidthRequestProperty, value); }
        }

        public static readonly BindableProperty HeightRequestProperty = BindableProperty.Create(nameof(HeightRequest),
            typeof(double), typeof(SkiaControl),
            -1.0);
        public double HeightRequest
        {
            get { return (double)GetValue(HeightRequestProperty); }
            set { SetValue(HeightRequestProperty, value); }
        }

        public static readonly BindableProperty MaximumHeightRequestProperty = BindableProperty.Create(nameof(MaximumHeightRequest),
            typeof(double), typeof(SkiaControl),
            double.PositiveInfinity);
        public double MaximumHeightRequest
        {
            get { return (double)GetValue(MaximumHeightRequestProperty); }
            set { SetValue(MaximumHeightRequestProperty, value); }
        }

        public static readonly BindableProperty MaximumWidthRequestProperty = BindableProperty.Create(nameof(MaximumWidthRequest),
            typeof(double), typeof(SkiaControl),
            double.PositiveInfinity);
        public double MaximumWidthRequest
        {
            get { return (double)GetValue(MaximumWidthRequestProperty); }
            set { SetValue(MaximumWidthRequestProperty, value); }
        }


        public static readonly BindableProperty MinimumWidthRequestProperty = BindableProperty.Create(nameof(MinimumWidthRequest),
            typeof(double), typeof(SkiaControl),
            -1.0);
        public double MinimumWidthRequest
        {
            get { return (double)GetValue(MinimumWidthRequestProperty); }
            set { SetValue(MinimumWidthRequestProperty, value); }
        }

        public static readonly BindableProperty MinimumHeightRequestProperty = BindableProperty.Create(nameof(MinimumHeightRequest),
            typeof(double), typeof(SkiaControl),
            -1.0);
        public double MinimumHeightRequest
        {
            get { return (double)GetValue(MinimumHeightRequestProperty); }
            set { SetValue(MinimumHeightRequestProperty, value); }
        }

        public virtual double X { get; set; }

        public virtual double Y { get; set; }

        private double width = -1;
        private double height = -1;

        public virtual double Width
        {
            get => width;
            set
            {
                if (value.Equals(width)) return;
                width = value;
                OnPropertyChanged();
            }
        }

        public virtual double Height
        {
            get => height;
            set
            {
                if (value.Equals(height)) return;
                height = value;
                OnPropertyChanged();
            }
        }

        public static readonly BindableProperty ShadowProperty = BindableProperty.Create(nameof(Shadow), typeof(Shadow), typeof(SkiaControl),
            default(Shadow));
        public Shadow Shadow
        {
            get { return (Shadow)GetValue(ShadowProperty); }
            set { SetValue(ShadowProperty, value); }
        }

        public virtual Geometry Clip { get; set; }

        public static readonly BindableProperty BackgroundProperty = BindableProperty.Create(nameof(Background),
            typeof(Brush), typeof(SkiaControl));

        // a bindable property as on MAUI, so a change redraws the control and its cache
        public virtual Brush Background
        {
            get { return (Brush)GetValue(BackgroundProperty); }
            set { SetValue(BackgroundProperty, value); }
        }

        public virtual Style Style { get; set; }

        public virtual Thickness Padding { get; set; }

        public virtual Thickness Margin { get; set; }

        public static readonly BindableProperty VerticalOptionsProperty = BindableProperty.Create(nameof(VerticalOptions),
            typeof(LayoutOptions),
            typeof(SkiaControl),
            LayoutOptions.Start);
        public LayoutOptions VerticalOptions
        {
            get { return (LayoutOptions)GetValue(VerticalOptionsProperty); }
            set { SetValue(VerticalOptionsProperty, value); }
        }

        public static readonly BindableProperty HorizontalOptionsProperty = BindableProperty.Create(nameof(HorizontalOptions),
            typeof(LayoutOptions),
            typeof(SkiaControl),
            LayoutOptions.Start);
        public LayoutOptions HorizontalOptions
        {
            get { return (LayoutOptions)GetValue(HorizontalOptionsProperty); }
            set { SetValue(HorizontalOptionsProperty, value); }
        }

        public static readonly BindableProperty BackgroundColorProperty = BindableProperty.Create(nameof(BackgroundColor),
            typeof(Color), typeof(SkiaControl),
            Colors.Transparent);

        public Color BackgroundColor
        {
            get { return (Color)GetValue(BackgroundColorProperty); }
            set { SetValue(BackgroundColorProperty, value); }
        }

        public virtual void Update()
        {
        }

        protected void RaiseSizeChanged()
        {
            SizeChanged?.Invoke(this, EventArgs.Empty);
        }

        protected virtual SizeRequest OnMeasure(double widthConstraint, double heightConstraint)
        {
            return new SizeRequest(new Size(widthConstraint, heightConstraint), new Size(0, 0));
        }

        public virtual void DisconnectHandlers()
        {
        }
    }
}
