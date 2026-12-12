using System.Threading;
using System.Threading.Tasks;

namespace BarracudaOverlay
{
    internal enum HeadsetEqPreset : byte
    {
        Game = 0x07,
        Music = 0x08,
        Movie = 0x09,
        Custom = 0xff
    }

    internal sealed class HeadsetEqualizer
    {
        internal const int BandCount = 10;
        private Request pending;

        public async Task<Snapshot> RequestAsync(HeadsetEqPreset? preset, CancellationToken cancellation,
            bool includeCurve = false, sbyte[] curve = null)
        {
            var request = new Request(preset, includeCurve, curve);
            if (cancellation.IsCancellationRequested || Interlocked.CompareExchange(ref pending, request, null) != null)
                return null;

            // Withdraw an unclaimed request so it cannot change the preset after a reconnect or timeout.
            if (await Task.WhenAny(request.Result.Task, Task.Delay(3500, cancellation)).ConfigureAwait(false) != request.Result.Task &&
                Interlocked.CompareExchange(ref pending, null, request) == request)
                return null;

            return await request.Result.Task.ConfigureAwait(false);
        }

        public Request TakeRequest()
        {
            return Interlocked.Exchange(ref pending, null);
        }

        internal sealed class Request
        {
            public readonly HeadsetEqPreset? Preset;
            public readonly bool IncludeCurve;
            public readonly sbyte[] Curve;
            public readonly TaskCompletionSource<Snapshot> Result =
                new TaskCompletionSource<Snapshot>(TaskCreationOptions.RunContinuationsAsynchronously);

            public Request(HeadsetEqPreset? preset, bool includeCurve, sbyte[] curve)
            {
                Preset = preset;
                IncludeCurve = includeCurve;
                Curve = curve;
            }
        }

        internal sealed class Snapshot
        {
            public readonly HeadsetEqPreset? Preset;
            public readonly sbyte[] Curve;

            public Snapshot(HeadsetEqPreset? preset, sbyte[] curve)
            {
                Preset = preset;
                Curve = curve;
            }
        }
    }
}
