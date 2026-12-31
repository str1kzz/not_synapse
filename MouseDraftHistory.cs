using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;

namespace BarracudaOverlay
{
    internal sealed partial class NocturneMousePage
    {
        // Only local snapshots. Undo must never send a command to the receiver.
        private sealed class HistoryEntry
        {
            internal string Json;
            internal bool? Light;
        }
        private readonly List<HistoryEntry> previousDrafts = new List<HistoryEntry>();
        private bool? trackedPower;
        private bool? RequestedLightPower;
        private void RequestLightPower(bool on)
        {
            RequestedLightPower=DeviceLightOn.HasValue && DeviceLightOn.Value!=on ? (bool?)on : null;
        }
        private string currentDraft;
        internal bool CanUndoDraft { get { return previousDrafts.Count > 0; } }

        private void ResetDraftHistory()
        {
            previousDrafts.Clear();
            RequestedLightPower=trackedPower=null;
            currentDraft = saved;
        }

        private void TrackDraft()
        {
            string snapshot = data.Serialize();
            if (snapshot == saved && !RequestedLightPower.HasValue) { ResetDraftHistory(); return; }
            if (snapshot == currentDraft && trackedPower==RequestedLightPower) return;
            previousDrafts.Add(new HistoryEntry { Json=currentDraft ?? saved, Light=trackedPower });
            trackedPower=RequestedLightPower;
            currentDraft = snapshot;
            while (previousDrafts.Count > 1 && (previousDrafts.Count > 40 ||
                   previousDrafts.Sum(s => (long)s.Json.Length) > 6000000))
                previousDrafts.RemoveAt(0);
        }

        private static BasiliskProfiles Snapshot(string json)
        {
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                return (BasiliskProfiles)new DataContractJsonSerializer(typeof(BasiliskProfiles)).ReadObject(stream);
        }

        internal void UndoDraft()
        {
            if (!CanUndoDraft || WriteTask != null) return;
            int last = previousDrafts.Count - 1;
            currentDraft = previousDrafts[last].Json;
            RequestedLightPower=trackedPower=previousDrafts[last].Light;
            previousDrafts.RemoveAt(last);
            data = Snapshot(currentDraft);
            HasChanges = currentDraft != saved || RequestedLightPower.HasValue;
            ClearResult();
            Rebuild();
            changed();
        }

        internal List<string[]> DraftChanges(bool[] dirty=null,List<Action> restore=null)
        {
            var rows=MouseDraftComparison.Compare(Snapshot(saved),data,dirty,restore);
            if(RequestedLightPower.HasValue)
            {
                if(dirty!=null) dirty[3]=true;
                if(restore!=null) restore.Add(null);
                rows.Add(new[]{"Мышь","Питание зон",RequestedLightPower.Value?"Выкл.":"Вкл.",RequestedLightPower.Value?"Вкл.":"Выкл."});
            }
            return rows;
        }
    }
}
