// A frame-time log for finding hitches (Android's MainActivity attaches it): any frame over 40 ms is logged with what the runtime did
// in it (garbage collections by generation, bytes allocated), and every 10 seconds a summary of the frames since. The lines share the
// log's clock with the File lines (what was loaded), so a hitch can be matched to a load.
using System;
using System.Diagnostics;
using Microsoft.Xna.Framework;

namespace OpenFF.Client
{
	using Game = Microsoft.Xna.Framework.Game;
	using GameTime = Microsoft.Xna.Framework.GameTime;

	internal sealed class HitchLog : GameComponent
	{
		/// <summary>Something more for the 10-second line (Android adds the screen's refresh rate), or null.</summary>
		public static Func<string> Extra;

		private const double HitchMs = 40.0;
		private const double WindowSeconds = 10.0;

		private long _last = Stopwatch.GetTimestamp();
		private int _g0, _g1, _g2;
		private long _allocated;
		private readonly float[] _times = new float[4096];
		private int _timeCount;
		private readonly Process _process = Process.GetCurrentProcess();
		private TimeSpan _cpuAtWindow;
		private long _gpuAt;
		private double _gpuSum; private int _gpuSamples;
		private int _frames, _over25, _over40;
		private double _sum, _worst;
		private long _windowStart = Stopwatch.GetTimestamp();
		private int _windowG0, _windowG1, _windowG2;
		private long _windowAllocated;

		private HitchLog(Game game) : base(game) { UpdateOrder = int.MinValue; }

		public static void Attach(Game game) { game.Components.Add(new HitchLog(game)); }

		// The overlay's numbers for the window, so a test run carries its own: the slowest hundredth of the frames as a rate, the share of the processor, the graphics chip, the memory.
		private string Stats(double seconds)
		{
			try
			{
				System.Text.StringBuilder text = new System.Text.StringBuilder();
				if (_timeCount > 0)
				{
					Array.Sort(_times, 0, _timeCount);
					int n = Math.Max(1, _timeCount / 100);
					double worst = 0;
					for (int i = 0; i < n; i++) worst += _times[_timeCount - 1 - i];
					text.Append(string.Format(System.Globalization.CultureInfo.InvariantCulture, "; 1% low {0:0} fps", 1000.0 / Math.Max(0.001, worst / n)));
				}
				_process.Refresh();
				TimeSpan cpu = _process.TotalProcessorTime;
				if (_cpuAtWindow != TimeSpan.Zero) text.Append(string.Format(System.Globalization.CultureInfo.InvariantCulture, "; CPU {0:0.0} cores", (cpu - _cpuAtWindow).TotalSeconds / Math.Max(0.1, seconds)));
				_cpuAtWindow = cpu;
				if (_gpuSamples > 0) text.Append(string.Format(System.Globalization.CultureInfo.InvariantCulture, "; GPU {0:0}%", _gpuSum / _gpuSamples));
				text.Append(string.Format(System.Globalization.CultureInfo.InvariantCulture, "; RAM {0:0} MB", _process.WorkingSet64 / 1048576.0));
				return text.ToString();
			}
			catch (Exception) { return ""; }
		}

		private static string SafeExtra() { try { return Extra?.Invoke() ?? ""; } catch (Exception) { return ""; } }

		public override void Update(GameTime gameTime)
		{
			long now = Stopwatch.GetTimestamp();
			double ms = (now - _last) * 1000.0 / Stopwatch.Frequency;
			_last = now;
			int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
			long allocated = GC.GetAllocatedBytesForCurrentThread();
			if (ms > HitchMs)
				Log.Write(LogChannel.General, string.Format("hitch: frame {0:F0} ms; GC +{1}/{2}/{3} (gen 0/1/2), {4} KB allocated; managed {5} MB", ms, g0 - _g0, g1 - _g1, g2 - _g2, (allocated - _allocated) >> 10, GC.GetTotalMemory(false) >> 20));
			_g0 = g0; _g1 = g1; _g2 = g2; _allocated = allocated;

			_frames++; _sum += ms; if (ms > _worst) _worst = ms;
			if (_timeCount < _times.Length) _times[_timeCount++] = (float)ms;
			if (now - _gpuAt >= Stopwatch.Frequency) { _gpuAt = now; double g = PerfOverlay.GpuPercent(); if (g >= 0) { _gpuSum += g; _gpuSamples++; } }
			if (ms > 25.0) _over25++;
			if (ms > HitchMs) _over40++;
			double seconds = (now - _windowStart) / (double)Stopwatch.Frequency;
			if (seconds >= WindowSeconds)
			{
				Log.Write(LogChannel.General, string.Format("frames: {0} in {1:F1} s, average {2:F1} ms, worst {3:F0} ms, {4} over 25 ms, {5} over 40 ms; GC {6}/{7}/{8}, {9} KB/s allocated",
					_frames, seconds, _sum / Math.Max(1, _frames), _worst, _over25, _over40, g0 - _windowG0, g1 - _windowG1, g2 - _windowG2, (long)((allocated - _windowAllocated) / 1024.0 / seconds)) + Stats(seconds) + SafeExtra());
				_frames = _over25 = _over40 = 0; _sum = _worst = 0; _timeCount = 0; _gpuSum = 0; _gpuSamples = 0;
				_windowStart = now; _windowG0 = g0; _windowG1 = g1; _windowG2 = g2; _windowAllocated = allocated;
			}
		}
	}
}
