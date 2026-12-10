using System.Collections;
using System.Runtime.CompilerServices;
using Color = DrawnUi.Color;

namespace DrawnUi.Draw
{
    public partial class SkiaControl : View
    {
        private static void ReportHotreloadChildAdded(SkiaControl control)
        {
        }

        private static void ReportHotreloadChildRemoved(SkiaControl control)
        {
        }

        public static Color TransparentColor = Colors.Transparent;
        public static Color WhiteColor = Colors.White;
        public static Color BlackColor = Colors.Black;
        public static Color RedColor = Colors.Red;

        protected override void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            try
            {
                base.OnPropertyChanged(propertyName);
            }
            catch (Exception e)
            {
                Super.Log($"[{propertyName}] {e}");
            }

            TrackExplicitPropertyChange(propertyName);

            if (propertyName == nameof(ZIndex))
            {
                Parent?.InvalidateViewsList();
                Repaint();
            }
            else if (propertyName.IsEither(
                         nameof(Opacity),
                         nameof(TranslationX), nameof(TranslationY),
                         nameof(Rotation),
                         nameof(AnchorX), nameof(AnchorY),
                         nameof(RotationX), nameof(RotationY),
                         nameof(ScaleX), nameof(ScaleY)
                     ))
            {
                Repaint();
            }
            else if (propertyName.IsEither(nameof(BackgroundColor), nameof(Background),
                         nameof(IsClippedToBounds)
                     ))
            {
                Update();
            }
            else if (propertyName == nameof(Shadow))
            {
                UpdatePlatformShadow();
            }
            else if (propertyName == nameof(Clip))
            {
                Update();
            }
            else if (propertyName == nameof(Padding))
            {
                // as on MAUI: a change made off the drawing thread (a background cache bake) is applied before the
                // next frame, never in the middle of that bake's layout where it was lost
                SyncUniqueAction(() =>
                {
                    UsePadding = OnPaddingSet(this.Padding);
                    InvalidateMeasure();
                }, 3);
            }
            else if (propertyName.IsEither(
                         nameof(HorizontalOptions), nameof(VerticalOptions)))
            {
                InvalidateMeasure();
            }
            else if (propertyName.IsEither(
                         nameof(Margin),
                         nameof(AddMarginTop),
                         nameof(AddMarginBottom),
                         nameof(AddMarginLeft),
                         nameof(AddMarginRight),
                         nameof(HeightRequest), nameof(WidthRequest),
                         nameof(MaximumWidthRequest), nameof(MinimumWidthRequest),
                         nameof(MaximumHeightRequest), nameof(MinimumHeightRequest)
                     ))
            {
                SyncUniqueAction(() =>
                {
                    InvalidateMeasure();
                    //if (UsingCacheType != SkiaCacheType.ImageDoubleBuffered)
                    {
                        UpdateSizeRequest();
                    }
                }, 1);
            }
            else if (propertyName.IsEither(nameof(IsVisible)))
            {
                OnVisibilityChanged(IsVisible);
                Repaint();
            }
        }
    }
}
