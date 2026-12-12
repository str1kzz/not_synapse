using System;
using System.Threading;
using System.Threading.Tasks;

namespace BarracudaOverlay
{
    internal enum HeadsetAutoOffDelay : byte
    {
        Disabled = 0,
        Minutes5 = 5,
        Minutes15 = 15,
        Minutes30 = 30,
        Minutes45 = 45,
        Minutes60 = 60
    }

    internal sealed class HeadsetAutoOff
    {
        private Request pending;

        internal static string Label(HeadsetAutoOffDelay delay)
        {
            return delay == HeadsetAutoOffDelay.Disabled ? "Выкл." : (byte)delay + " мин";
        }

        internal static HeadsetAutoOffDelay? Decode(int? minutes)
        {
            if (!minutes.HasValue || minutes < Byte.MinValue || minutes > Byte.MaxValue ||
                !Enum.IsDefined(typeof(HeadsetAutoOffDelay), (byte)minutes.Value))
                return null;
            return (HeadsetAutoOffDelay)minutes.Value;
        }

        internal async Task<HeadsetAutoOffDelay?> RequestAsync(HeadsetAutoOffDelay? delay, CancellationToken cancellation)
        {
            if (delay.HasValue && !Decode((byte)delay.Value).HasValue)
                return null;
            var request = new Request(delay);
            if (cancellation.IsCancellationRequested || Interlocked.CompareExchange(ref pending, request, null) != null)
                return null;

            // Withdraw an unclaimed request before the direct watcher can resume after a disconnect or Synapse.
            if (await Task.WhenAny(request.Result.Task, Task.Delay(3500, cancellation)).ConfigureAwait(false) != request.Result.Task &&
                Interlocked.CompareExchange(ref pending, null, request) == request)
                return null;

            return await request.Result.Task.ConfigureAwait(false);
        }

        internal Request TakeRequest()
        {
            return Interlocked.Exchange(ref pending, null);
        }

        internal void DiscardPending()
        {
            Request request = TakeRequest();
            if (request != null)
                request.Result.TrySetResult(null);
        }

        internal sealed class Request
        {
            internal readonly HeadsetAutoOffDelay? Delay;
            internal readonly TaskCompletionSource<HeadsetAutoOffDelay?> Result =
                new TaskCompletionSource<HeadsetAutoOffDelay?>(TaskCreationOptions.RunContinuationsAsynchronously);

            internal Request(HeadsetAutoOffDelay? delay)
            {
                Delay = delay;
            }
        }
    }
}
