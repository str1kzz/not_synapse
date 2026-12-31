using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    // One instance per save. Resolve links on the window thread so the Raw Input
    // subscription follows the current effect. The worker keeps one output session.
    internal sealed class BasiliskChromaProfiles : IDisposable
    {
        private readonly BasiliskLocalRuntime.Platform system;
        private readonly Action<bool> listen;
        private readonly Timer timer=new Timer { Interval=250 };
        private readonly Dictionary<string,BasiliskChromaOptions> games=
            new Dictionary<string,BasiliskChromaOptions>(StringComparer.OrdinalIgnoreCase);
        private readonly BasiliskChromaOptions fallback;
        private volatile BasiliskChromaOptions active;
        private int lastOwner;
        private long checkedAt;
        private bool disposed;

        internal BasiliskChromaProfiles(BasiliskProfiles data,BasiliskLocalRuntime.Platform system,Action<bool> listen)
        {
            this.system=system;
            this.listen=listen;
            fallback=data.Chroma.Copy();
            foreach (var profile in data.Profiles)
            {
                if (profile.GameChroma==null) continue;
                var effect=profile.GameChroma.Copy();
                foreach (string path in profile.ApplicationPaths) games.Add(path,effect);
            }
            timer.Tick+=delegate { Refresh(); };
            Refresh();
            timer.Enabled=games.Count>0;
        }

        internal BasiliskChromaOptions Active { get { return active; } }

        internal void Refresh()
        {
            if (disposed) return;
            var next=fallback;
            if (games.Count>0)
            {
                var foreground=system.Foreground();
                int pid=foreground==IntPtr.Zero ? 0 : system.Owner(foreground);
                if (pid>0 && pid!=system.Self)
                {
                    long now=system.Milliseconds;
                    if (pid==lastOwner && now-checkedAt<2000) return;
                    string path=system.ApplicationPath(pid);
                    if (system.Foreground()!=foreground || system.Owner(foreground)!=pid) path=null;
                    lastOwner=path==null ? 0 : pid;
                    checkedAt=now;
                    if (path==null || !games.TryGetValue(path,out next)) next=fallback;
                }
                else lastOwner=0;
            }
            if (active==next) return;
            if (active!=null && active.Reacts) listen(false);
            if (next.Reacts) listen(true);
            active=next;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed=true;
            timer.Dispose();
            if (active.Reacts) listen(false);
        }
    }
}
