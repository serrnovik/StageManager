using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;

namespace StageManager.Model
{
	[System.Diagnostics.DebuggerDisplay("{Title}")]
	public class SceneModel : INotifyPropertyChanged
	{
		public event PropertyChangedEventHandler? PropertyChanged;
		private bool _isVisible;
		private bool _isWindowPickerOpen;
		private bool _isOverflowGroup;
		private string _overflowTitle = "More windows";
		private Scene? _scene;

		public static SceneModel FromScene(Scene scene)
		{
			var model = new SceneModel();
			model.Id = scene.Id;
			model.Windows = new ObservableCollection<WindowModel>(scene.Windows.Select(w => new WindowModel(w)));
			model.UpdateDisplayWindows(_ => true);
			model.Scene = scene;
			return model;
		}

		public static SceneModel CreateOverflowGroup()
		{
			return new SceneModel
			{
				Id = Guid.Empty,
				_isOverflowGroup = true,
				IsVisible = true
			};
		}

		public SceneModel()
		{
			Updated = DateTime.UtcNow;
			RaisePropertyChanged(nameof(HasMultipleWindows));
		}

		public void UpdateDisplayWindows(Func<WindowModel, bool> predicate)
		{
			var windows = Windows.ToArray();
			foreach (var window in windows)
				window.RefreshTransientState();

			var displayWindows = windows.Where(predicate).ToArray();
			var changed = false;

			for (int i = 0; i < displayWindows.Length; i++)
			{
				if (DisplayWindows.Count > i && DisplayWindows[i].Handle == displayWindows[i].Handle)
					continue;

				var windowToMove = DisplayWindows.FirstOrDefault(w => w.Handle == displayWindows[i].Handle);
				if (windowToMove is object)
				{
					DisplayWindows.Move(DisplayWindows.IndexOf(windowToMove), i);
				}
				else
				{
					DisplayWindows.Insert(i, displayWindows[i]);
				}

				changed = true;
			}

			for (int i = DisplayWindows.Count - 1; i >= 0; i--)
			{
				if (!displayWindows.Any(w => w.Handle == DisplayWindows[i].Handle))
				{
					DisplayWindows.RemoveAt(i);
					changed = true;
				}
			}

			if (changed)
			{
				RaisePropertyChanged(nameof(HasMultipleWindows));
				RaisePropertyChanged(nameof(HasDisplayWindows));
				RaisePropertyChanged(nameof(PrimaryDisplayWindow));
				RaisePropertyChanged(nameof(StackDepth));
			}
		}

		public void UpdateFromScene(Scene updatedScene)
		{
			if (Id != updatedScene.Id)
				throw new NotSupportedException();

			Scene = updatedScene;

			var existingWindows = Windows
				.GroupBy(w => w.Handle)
				.ToDictionary(g => g.Key, g => g.First());
			var updatedWindows = updatedScene.Windows
				.GroupBy(w => w.Handle)
				.Select(g => g.Last())
				.ToArray();

			Windows.Clear();
			foreach (var updatedWindow in updatedWindows)
			{
				if (existingWindows.TryGetValue(updatedWindow.Handle, out var windowModel))
				{
					windowModel.Window = updatedWindow;
				}
				else
				{
					windowModel = new WindowModel(updatedWindow);
				}

				Windows.Add(windowModel);
			}

			Updated = DateTime.UtcNow;
			UpdateDisplayWindows(_ => true);
			RaisePropertyChanged(nameof(HasMultipleWindows));
		}

		public void UpdateOverflowWindows(IEnumerable<SceneModel> scenes, string title)
		{
			if (!IsOverflowGroup)
				throw new NotSupportedException();

			var windows = scenes.SelectMany(s => s.DisplayWindows).ToArray();
			var changed = !HasSameWindows(windows);
			if (changed)
			{
				Windows.Clear();
				foreach (var window in windows)
					Windows.Add(window);
			}

			changed |= _overflowTitle != title;
			_overflowTitle = title;
			UpdateDisplayWindows(_ => true);
			if (changed)
			{
				Updated = DateTime.UtcNow;
				RaisePropertyChanged(nameof(Title));
				RaisePropertyChanged(nameof(HasMultipleWindows));
				RaisePropertyChanged(nameof(StackDepth));
			}
		}

		public bool HasSameWindows(IEnumerable<WindowModel> windows)
		{
			var handles = windows.Select(w => w.Handle).ToArray();
			if (Windows.Count != handles.Length)
				return false;

			for (var i = 0; i < handles.Length; i++)
			{
				if (Windows[i].Handle != handles[i])
					return false;
			}

			return true;
		}

		private void Scene_SelectedChanged(object? sender, EventArgs e)
		{
			Updated = DateTime.UtcNow;
		}

		public Guid Id { get; set; }

		public Scene? Scene
		{
			get => _scene;
			private set
			{
				if (_scene is object)
					_scene.SelectedChanged -= Scene_SelectedChanged;

				_scene = value;

				if (_scene is object)
					_scene.SelectedChanged += Scene_SelectedChanged;
			}
		}

		public string Title => IsOverflowGroup ? _overflowTitle : Scene?.Title ?? "";

		public bool HasMultipleWindows => IsOverflowGroup || DisplayWindows.Count > 1;

		public bool HasDisplayWindows => DisplayWindows.Count > 0;

		public WindowModel? PrimaryDisplayWindow => DisplayWindows.FirstOrDefault();

		public int StackDepth => Math.Min(3, Math.Max(1, DisplayWindows.Count));

		public bool IsOverflowGroup => _isOverflowGroup;

		internal static void ApplyVisibility(IEnumerable<SceneModel> scenes, IEnumerable<SceneModel> visible)
		{
			// Collapsing a card even briefly unregisters its DWM thumbnail.
			var selected = visible.ToHashSet();
			foreach (var scene in scenes)
				scene.IsVisible = selected.Contains(scene);
		}

		public bool IsVisible
		{
			get => _isVisible;
			set
			{
				if (_isVisible != value)
				{
					_isVisible = value;
					RaisePropertyChanged();
					RaisePropertyChanged(nameof(Visibility));
				}
			}
		}

		public bool IsWindowPickerOpen
		{
			get => _isWindowPickerOpen;
			set
			{
				if (_isWindowPickerOpen != value)
				{
					_isWindowPickerOpen = value;
					RaisePropertyChanged();
				}
			}
		}

		public DateTime Updated { get; private set; }

		private void RaisePropertyChanged([System.Runtime.CompilerServices.CallerMemberName] string memberName = "")
		{
			PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(memberName));
		}

		public System.Windows.Visibility Visibility => IsVisible ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;

		public ObservableCollection<WindowModel> Windows { get; set; } = new ObservableCollection<WindowModel>();

		public ObservableCollection<WindowModel> DisplayWindows { get; } = new ObservableCollection<WindowModel>();
	}
}
