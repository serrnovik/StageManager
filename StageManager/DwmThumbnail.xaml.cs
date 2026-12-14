using StageManager.Native;
using StageManager.Native.Interop;
using StageManager.Native.PInvoke;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace StageManager
{
	/// <summary>
	/// Interaction logic for DwmThumbnail.xaml
	/// </summary>
	public partial class DwmThumbnail : UserControl
	{
		public DwmThumbnail()
		{
			InitializeComponent();
			LayoutUpdated += DwmThumbnail_LayoutUpdated;
			Loaded += DwmThumbnail_Loaded;
			Unloaded += DwmThumbnail_Unloaded;
		}

		private IntPtr _dwmThumbnail;
		private IntPtr _registeredPreviewHandle;
		private IntPtr _registeredHostHandle;
		private Window? _window;
		private Point? _dpiScaleFactor;
		private RECT? _lastThumbnailRect;
		private RECT? _lastSourceRect;
		private const byte PreviewOpacity = 222;

		public static readonly DependencyProperty PreviewHandleProperty = DependencyProperty.Register(nameof(PreviewHandle),
			   typeof(IntPtr),
			   typeof(DwmThumbnail),
			   new PropertyMetadata(IntPtr.Zero));

		public IntPtr PreviewHandle
		{
			get { return (IntPtr)GetValue(PreviewHandleProperty); }
			set { SetValue(PreviewHandleProperty, value); }
		}

		private Point GetDpiScaleFactor()
		{
			if (_dpiScaleFactor is null)
			{
				var source = PresentationSource.FromVisual(this);
				_dpiScaleFactor = source?.CompositionTarget != null ? new Point(source.CompositionTarget.TransformToDevice.M11, source.CompositionTarget.TransformToDevice.M22) : new Point(1.0d, 1.0d);
			}

			return _dpiScaleFactor.Value;
		}

		protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
		{
			_dpiScaleFactor = null;
			base.OnDpiChanged(oldDpi, newDpi);
		}

		protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
		{
			base.OnPropertyChanged(e);

			if (e.Property == PreviewHandleProperty)
			{
				ReleaseCapture();
				if (IsLoaded)
					snapshotImage.Source = null;
				UpdateThumbnailProperties();
			}

			if (e.Property == IsVisibleProperty)
			{
				if ((bool)e.NewValue)
					UpdateThumbnailProperties();
				else
					ReleaseCapture();
			}
		}

		private void DwmThumbnail_Loaded(object sender, RoutedEventArgs e)
		{
			WindowSnapshotCache.PreviewChanged -= WindowSnapshotCache_PreviewChanged;
			WindowSnapshotCache.PreviewChanged += WindowSnapshotCache_PreviewChanged;
			UpdateThumbnailProperties();
		}

		private void DwmThumbnail_Unloaded(object sender, RoutedEventArgs e)
		{
			WindowSnapshotCache.PreviewChanged -= WindowSnapshotCache_PreviewChanged;
			ReleaseCapture();
		}

		private void WindowSnapshotCache_PreviewChanged(IntPtr handle)
		{
			// Recheck after the minimize or restore operation has completed.
			Dispatcher.BeginInvoke(() =>
			{
				if (handle == PreviewHandle)
					UpdateThumbnailProperties();
			}, DispatcherPriority.Background);
		}

		private void DwmThumbnail_LayoutUpdated(object? sender, EventArgs e)
		{
			UpdateThumbnailProperties();
		}

		public static Rect BoundsRelativeTo(FrameworkElement element, Visual relativeTo)
		{
			var topLeft = element.TransformToVisual(relativeTo).Transform(new Point(0, 0));
			return new Rect(topLeft, new Size(element.ActualWidth, element.ActualHeight));
		}

		private void StartCapture()
		{
			if (PreviewHandle == IntPtr.Zero)
				return;

			var windowHandle = (PresentationSource.FromVisual(this) as HwndSource)?.Handle ?? IntPtr.Zero;
			if (windowHandle == IntPtr.Zero)
				return;

			if (_dwmThumbnail != IntPtr.Zero && _registeredHostHandle == windowHandle && _registeredPreviewHandle == PreviewHandle)
				return;

			ReleaseCapture();

			var hr = NativeMethods.DwmRegisterThumbnail(windowHandle, PreviewHandle, out _dwmThumbnail);
			if (hr != 0)
				return;

			_registeredHostHandle = windowHandle;
			_registeredPreviewHandle = PreviewHandle;
		}

		private void ReleaseCapture()
		{
			if (_dwmThumbnail != IntPtr.Zero)
				NativeMethods.DwmUnregisterThumbnail(_dwmThumbnail);

			_dwmThumbnail = IntPtr.Zero;
			_registeredHostHandle = IntPtr.Zero;
			_registeredPreviewHandle = IntPtr.Zero;
			_lastThumbnailRect = null;
			_lastSourceRect = null;
		}

		private Window? FindWindow() => _window ??= Window.GetWindow(this);

		private Visual? FindHostVisual()
		{
			return PresentationSource.FromVisual(this)?.RootVisual as Visual ?? FindWindow();
		}

		private void UpdateThumbnailProperties()
		{
			if (!IsLoaded || !IsVisible || PreviewHandle == IntPtr.Zero)
				return;

			if (Win32.IsIconic(PreviewHandle) || !Win32.IsWindowVisible(PreviewHandle)
				|| Win32Helper.IsCloaked(PreviewHandle) || HasVisibleOwnedPopup())
			{
				ShowFallback();
				return;
			}

			StartCapture();
			if (_dwmThumbnail == IntPtr.Zero)
			{
				ShowFallback();
				return;
			}

			var dpi = GetDpiScaleFactor();

			var host = FindHostVisual();
			if (host is null)
				return;

			Rect previewBounds;
			try
			{
				previewBounds = BoundsRelativeTo(this, host);
			}
			catch (InvalidOperationException)
			{
				ReleaseCapture();
				return;
			}

			var thumbnailRect = CreateDestinationRect(previewBounds, dpi);
			var sourceRect = CreateSourceRect(thumbnailRect);

			if (sourceRect is null)
			{
				ShowFallback();
				return;
			}

			if (_lastThumbnailRect is RECT last
				&& last.top == thumbnailRect.top
				&& last.left == thumbnailRect.left
				&& last.bottom == thumbnailRect.bottom
				&& last.right == thumbnailRect.right
				&& RectsEqual(_lastSourceRect, sourceRect))
			{
				return;
			}

			var flags = DWM_TNP.DWM_TNP_VISIBLE | DWM_TNP.DWM_TNP_OPACITY | DWM_TNP.DWM_TNP_RECTDESTINATION | DWM_TNP.DWM_TNP_SOURCECLIENTAREAONLY | DWM_TNP.DWM_TNP_RECTSOURCE;

			var props = new DWM_THUMBNAIL_PROPERTIES
			{
				fVisible = true,
				dwFlags = (int)flags,
				opacity = PreviewOpacity,
				rcDestination = thumbnailRect,
				rcSource = sourceRect.Value,
				fSourceClientAreaOnly = true
			};
			if (NativeMethods.DwmUpdateThumbnailProperties(_dwmThumbnail, ref props) != 0)
			{
				ShowFallback();
				return;
			}

			snapshotImage.Source = null;
			fallbackIcon.Visibility = Visibility.Collapsed;
			_lastThumbnailRect = thumbnailRect;
			_lastSourceRect = sourceRect;
		}

		private bool HasVisibleOwnedPopup()
		{
			if (PreviewHandle == IntPtr.Zero)
				return false;

			var popup = Win32.GetLastActivePopup(PreviewHandle);
			return popup != IntPtr.Zero
				&& popup != PreviewHandle
				&& Win32.IsWindowVisible(popup);
		}

		private void ShowFallback()
		{
			ReleaseCapture();
			var snapshot = WindowSnapshotCache.Get(PreviewHandle);
			if (!ReferenceEquals(snapshotImage.Source, snapshot))
				snapshotImage.Source = snapshot;
			fallbackIcon.Visibility = snapshot is null ? Visibility.Visible : Visibility.Collapsed;
		}

		private static RECT CreateDestinationRect(Rect bounds, Point dpi)
		{
			var left = (int)Math.Round(bounds.Left * dpi.X);
			var top = (int)Math.Round(bounds.Top * dpi.Y);
			var width = Math.Max(0, (int)Math.Round(bounds.Width * dpi.X));
			var height = Math.Max(0, (int)Math.Round(bounds.Height * dpi.Y));

			return new RECT
			{
				left = left,
				top = top,
				right = left + width,
				bottom = top + height
			};
		}

		private RECT? CreateSourceRect(RECT destinationRect)
		{
			var width = destinationRect.right - destinationRect.left;
			var height = destinationRect.bottom - destinationRect.top;
			if (width <= 0 || height <= 0)
				return null;

			if (NativeMethods.DwmQueryThumbnailSourceSize(_dwmThumbnail, out var sourceSize) != 0
				|| sourceSize.cx <= 0
				|| sourceSize.cy <= 0)
			{
				return null;
			}

			var destinationAspect = width / (double)height;
			var sourceAspect = sourceSize.cx / (double)sourceSize.cy;
			var sourceWidth = sourceSize.cx;
			var sourceHeight = sourceSize.cy;

			if (sourceAspect > destinationAspect)
				sourceWidth = Math.Max(1, (int)Math.Round(sourceSize.cy * destinationAspect));
			else if (sourceAspect < destinationAspect)
				sourceHeight = Math.Max(1, (int)Math.Round(sourceSize.cx / destinationAspect));

			var left = Math.Max(0, (sourceSize.cx - sourceWidth) / 2);
			var top = Math.Max(0, (sourceSize.cy - sourceHeight) / 2);

			return new RECT
			{
				left = left,
				top = top,
				right = left + sourceWidth,
				bottom = top + sourceHeight
			};
		}

		private static bool RectsEqual(RECT? first, RECT? second)
		{
			if (!first.HasValue || !second.HasValue)
				return first.HasValue == second.HasValue;

			return first.Value.top == second.Value.top
				&& first.Value.left == second.Value.left
				&& first.Value.bottom == second.Value.bottom
				&& first.Value.right == second.Value.right;
		}
	}
}
