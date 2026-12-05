// The performance display: a small plate in the screen's top-left corner over the game (Quality of Life > Performance display).
// Basic shows the frames a second and the frame time; Full adds the slowest frames of the last ten seconds (the "1% low", which is what
// stutter looks like in numbers), the game's share of the processor, the graphics chip's load where the device lets a program read it,
// and the memory the game holds against what the device has.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace OpenFF.Client
{
	using Game = Microsoft.Xna.Framework.Game;
	using GameTime = Microsoft.Xna.Framework.GameTime;
	using Color = Microsoft.Xna.Framework.Color;

	internal sealed class PerfOverlay : DrawableGameComponent
	{
		private const int Keep = 600;            // the frames kept: ten seconds at 60 a second
		private const double RefreshSeconds = 0.5;

		private readonly float[] _ms = new float[Keep];
		private readonly float[] _sorted = new float[Keep];
		private int _count, _head;
		private long _last;
		private long _lastRefresh;
		private SpriteBatch _batch;
		private string[] _lines = Array.Empty<string>();

		private readonly Process _process = Process.GetCurrentProcess();
		private readonly int _cores = Math.Max(1, Environment.ProcessorCount);
		private TimeSpan _cpuBefore;
		private long _cpuBeforeAt;
		private double _cpuCores = -1;

		private static bool _gpuLooked;
		private static string _gpuFile;
		private double _gpuPercent = -1;
		private static readonly string[] GpuFiles =
		{
			"/sys/class/kgsl/kgsl-3d0/gpu_busy_percentage",   // Qualcomm Adreno: a percent
			"/sys/class/kgsl/kgsl-3d0/gpubusy",               // Adreno: busy and total counts
			"/sys/class/misc/mali0/device/utilisation",       // Mali: a percent
			"/sys/class/devfreq/gpufreq/load",
		};

		private PerfOverlay(Game game) : base(game) { DrawOrder = int.MaxValue - 6; }   // over the game, under the Esc menu

		public static void Attach(Game game) => game.Components.Add(new PerfOverlay(game));

		public override void Draw(GameTime gameTime)
		{
			int level = Qol.S.PerfDisplay;
			if (level <= 0) { _last = 0; _count = 0; _lines = Array.Empty<string>(); return; }
			long now = Stopwatch.GetTimestamp();
			if (_last != 0)
			{
				_ms[_head] = (float)((now - _last) * 1000.0 / Stopwatch.Frequency);
				_head = (_head + 1) % Keep;
				if (_count < Keep) _count++;
			}
			_last = now;
			if ((now - _lastRefresh) / (double)Stopwatch.Frequency >= RefreshSeconds) { _lastRefresh = now; Refresh(level, now); }
			if (PauseMenu.IsOpen || RenderTest.Active || _lines.Length == 0) return;
			var framed = WideScreen.EnterFrame(GraphicsDevice);
			try { DrawPlate(); }
			finally { WideScreen.Leave(GraphicsDevice, framed); }
		}

		private void Refresh(int level, long now)
		{
			// The frames a second and the frame time: the frames of the last second.
			double sum = 0; int n = 0;
			for (int i = 1; i <= _count && sum < 1000.0; i++) { sum += _ms[(_head - i + Keep) % Keep]; n++; }
			if (n == 0 || sum <= 0) return;
			List<string> lines = new List<string>();
			lines.Add(string.Format(CultureInfo.InvariantCulture, "{0:0} FPS   {1:0.0} ms", n * 1000.0 / sum, sum / n));
			if (level >= 2)
			{
				// The slowest hundredth of the last ten seconds, as a frame rate, and the slowest frame.
				for (int i = 0; i < _count; i++) _sorted[i] = _ms[i];
				Array.Sort(_sorted, 0, _count);
				int worstCount = Math.Max(1, _count / 100);
				double worstSum = 0;
				for (int i = 0; i < worstCount; i++) worstSum += _sorted[_count - 1 - i];
				double low = worstSum / worstCount;
				lines.Add(string.Format(CultureInfo.InvariantCulture, "1% low {0:0} FPS   worst {1:0} ms", 1000.0 / Math.Max(0.001, low), _sorted[_count - 1]));
				ReadCpu(now);
				if (_cpuCores >= 0) lines.Add(string.Format(CultureInfo.InvariantCulture, "CPU {0:0}%   ({1:0.0} of {2} cores)", _cpuCores * 100.0 / _cores, _cpuCores, _cores));
				_gpuPercent = GpuPercent();
				if (_gpuPercent >= 0) lines.Add(string.Format(CultureInfo.InvariantCulture, "GPU {0:0}%", _gpuPercent));
				try
				{
					_process.Refresh();
					double used = _process.WorkingSet64 / 1073741824.0;
					double total = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1073741824.0;
					lines.Add(string.Format(CultureInfo.InvariantCulture, total > 0 ? "RAM {0:0.0} / {1:0.0} GB" : "RAM {0:0.0} GB", used, total));
				}
				catch (Exception) { }
			}
			_lines = lines.ToArray();
		}

		private void ReadCpu(long now)
		{
			try
			{
				_process.Refresh();
				TimeSpan cpu = _process.TotalProcessorTime;
				double seconds = (now - _cpuBeforeAt) / (double)Stopwatch.Frequency;
				if (_cpuBeforeAt != 0 && seconds > 0.05) _cpuCores = Math.Max(0, (cpu - _cpuBefore).TotalSeconds / seconds);
				_cpuBefore = cpu; _cpuBeforeAt = now;
			}
			catch (Exception) { _cpuCores = -1; }
		}

		// The graphics chip's load is not a thing every device lets a program read: tried once, in the places the common chips keep it.
		/// <summary>The graphics chip's load now, in percent; -1 where it cannot be read.</summary>
		internal static double GpuPercent()
		{
			try
			{
				if (!_gpuLooked)
				{
					_gpuLooked = true;
					foreach (string file in GpuFiles)
					{
						try { if (File.Exists(file) && File.ReadAllText(file).Length > 0) { _gpuFile = file; break; } } catch (Exception) { }
					}
					Log.Write(LogChannel.General, "perf: " + (_gpuFile == null ? "the graphics chip's load cannot be read here" : "the graphics chip's load is read from " + _gpuFile));
				}
				if (_gpuFile == null) return -1;
				string text = File.ReadAllText(_gpuFile).Trim();
				string[] parts = text.Split(new[] { ' ', '\t', '%' }, StringSplitOptions.RemoveEmptyEntries);
				if (parts.Length >= 2 && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double busy) && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double all) && all > 0)
					return Math.Min(100, busy * 100.0 / all);
				if (parts.Length >= 1 && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double percent))
					return Math.Clamp(percent, 0, 100);
				return -1;
			}
			catch (Exception) { _gpuFile = null; return -1; }
		}

		private void DrawPlate()
		{
			GlobalScope.Graphics graphics = GlobalScope.m_Graphics;
			if (graphics == null) return;
			if (_batch == null) _batch = new SpriteBatch(GraphicsDevice);
			Ui.Ensure(GraphicsDevice);
			Viewport view = GraphicsDevice.Viewport;
			const int size = 9;
			float line = Ui.LineHeight(size);
			float width = 0;
			foreach (string l in _lines) width = Math.Max(width, Ui.Width(graphics, l, size));
			// Under the quality-of-life note when that is up.
			int noteLines = Qol.Lines().Count;
			int top = 6 + (noteLines > 0 ? (int)Math.Ceiling(line * noteLines) + 8 + 6 : 0);
			Rectangle plate = new Rectangle(6, top, (int)Math.Ceiling(width) + 16, (int)Math.Ceiling(line * _lines.Length) + 8);
			_batch.Begin(SpriteSortMode.Deferred, BlendState.NonPremultiplied);
			Ui.Fill(_batch, Ui.Scale(plate, view), new Color(0, 0, 0, 150));
			_batch.End();
			graphics.SetImageOrigin(0f, 0f);
			graphics.SetImageRotation(0f);
			graphics.SetImageScale(1f, 1f);
			graphics.DrawStringStart();
			for (int i = 0; i < _lines.Length; i++) Ui.Left(graphics, _lines[i], plate.X + 8, plate.Y + 4 + i * line, line, size, Ui.Text);
			graphics.DrawStringEnd();
		}
	}
}
