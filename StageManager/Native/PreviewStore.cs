using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace StageManager.Native
{
	// A one-launch handoff. No window titles, executable paths or plaintext images on disk.
	internal static class PreviewStore
	{
		private const int MaxBytes = 16 * 1024 * 1024;
		public static string Path { get; } = System.IO.Path.Combine(
			Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
			"StageManager", $"previews-v1-{System.Diagnostics.Process.GetCurrentProcess().SessionId}.bin");

		public static void Save(string path, IEnumerable<(IntPtr Handle, IntPtr Marker, BitmapSource Image)> snapshots)
		{
			try
			{
				using var buffer = new MemoryStream();
				using var writer = new BinaryWriter(buffer);
				foreach (var (handle, marker, image) in snapshots)
				{
					int width = image.PixelWidth, height = image.PixelHeight;
					if (buffer.Length + 24 + 4L * width * height > MaxBytes)
						continue;

					var pixels = new byte[width * height * 4];
					new FormatConvertedBitmap(image, PixelFormats.Bgr32, null, 0).CopyPixels(pixels, width * 4, 0);
					writer.Write(handle.ToInt64());
					writer.Write(marker.ToInt64());
					writer.Write(width);
					writer.Write(height);
					writer.Write(pixels);
				}

				if (buffer.Length == 0)
					return;

				Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
				File.WriteAllBytes(path, ProtectedData.Protect(buffer.ToArray(), null, DataProtectionScope.CurrentUser));
			}
			catch (Exception ex)
			{
				App.Log(ex);
			}
		}

		public static void Restore(string path, Action<IntPtr, IntPtr, BitmapSource> accept)
		{
			try
			{
				if (!File.Exists(path))
					return;

				byte[] encrypted;
				using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None, 4096, FileOptions.DeleteOnClose))
				{
					if (file.Length > MaxBytes + 65536)
						return;
					encrypted = new byte[file.Length];
					file.ReadExactly(encrypted);
				}

				var data = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
				using var reader = new BinaryReader(new MemoryStream(data));
				while (reader.BaseStream.Position < data.Length)
				{
					var handle = (IntPtr)reader.ReadInt64();
					var marker = (IntPtr)reader.ReadInt64();
					int width = reader.ReadInt32(), height = reader.ReadInt32();
					if (width <= 0 || height <= 0 || (long)width * height > (data.Length - reader.BaseStream.Position) / 4)
						return;

					var pixels = reader.ReadBytes(width * height * 4);
					var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, width * 4);
					image.Freeze();
					accept(handle, marker, image);
				}
			}
			catch (CryptographicException) { } // Truncated or unavailable to this Windows account.
			catch (Exception ex)
			{
				App.Log(ex);
			}
		}
	}
}
