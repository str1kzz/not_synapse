using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed class HeadsetAutoOffMenu : NocturneActionItem
    {
        private readonly HeadsetAutoOff autoOff;
        private readonly Func<HeadsetLink> currentLink;
        private readonly Func<Task<SynapseCloseResult>> closeSynapse;
        private readonly CancellationToken cancellation;
        private readonly NocturneSynapseActionItem synapseAction = new NocturneSynapseActionItem();
        private readonly NocturneMenuNoteItem offlineNotice = new NocturneMenuNoteItem(
            "Нет связи с гарнитурой", "Включите её и подключитесь по 2,4 ГГц.");
        private readonly ToolStripMenuItem statusItem = new ToolStripMenuItem { Enabled = false };
        private HeadsetAutoOffDelay? confirmed;
        private Availability availability;
        private bool busy;
        private int connectionRevision;

        private enum Availability { Offline, Synapse, Ready }

        internal HeadsetAutoOffMenu(ContextMenuStrip menu, HeadsetAutoOff autoOff, Func<HeadsetLink> currentLink,
            Func<Task<SynapseCloseResult>> closeSynapse, CancellationToken cancellation)
            : base("Автоотключение Razer", NocturneIcon.Timer)
        {
            this.autoOff = autoOff;
            NocturneHelp.Menu(DropDown);
            this.currentLink = currentLink;
            this.closeSynapse = closeSynapse;
            this.cancellation = cancellation;

            DropDownItems.Add(new NocturneMenuNoteItem("Автоотключение", "После простоя при работе от батареи"));
            DropDownItems.Add(synapseAction);
            DropDownItems.Add(offlineNotice);
            DropDownItems.Add(new ToolStripSeparator());
            foreach (HeadsetAutoOffDelay delay in Enum.GetValues(typeof(HeadsetAutoOffDelay)))
            {
                var choice = delay;
                var item = new ToolStripMenuItem(HeadsetAutoOff.Label(delay)) { Tag = delay };
                item.Click += async delegate { await UpdateTimer(choice); };
                DropDownItems.Add(item);
            }
            DropDownItems.Add(statusItem);
            synapseAction.Click += async delegate { await CloseSynapse(); };
            menu.Opening += async delegate { await UpdateTimer(null); };
            DropDownOpening += async delegate
            {
                if (GetAvailability() != availability)
                    await UpdateTimer(null);
            };
            DropDown.Closing += delegate(object sender, ToolStripDropDownClosingEventArgs e)
            {
                if (e.CloseReason == ToolStripDropDownCloseReason.ItemClicked)
                    e.Cancel = true;
            };
            NocturneMenuRenderer.StyleDropDown(DropDown, 250);
            ShowSynapseAction(NocturneSynapseState.Action, "Закрыть Synapse", "Таймер станет доступен");
            Render(null);
        }

        internal async void ObserveLink(HeadsetLink previous, HeadsetLink current)
        {
            if (previous != current)
            {
                connectionRevision++;
                confirmed = null;
            }
            if (MenuVisible && (previous != current || availability != GetAvailability()))
                await UpdateTimer(null);
        }

        private bool MenuVisible { get { return DropDown.Visible || (Owner != null && Owner.Visible); } }

        internal async void ShowFromSettings(Control anchor)
        {
            // Opening the child menu directly skips the tray menu's Opening callback.
            var refresh = UpdateTimer(null);
            DropDown.Show(anchor, anchor.Width, 0);
            await refresh;
        }

        private Availability GetAvailability()
        {
            if (Battery.SynapseRunning())
                return Availability.Synapse;
            return currentLink() == HeadsetLink.Connected ? Availability.Ready : Availability.Offline;
        }

        private async Task UpdateTimer(HeadsetAutoOffDelay? desired)
        {
            if (IsDisposed || cancellation.IsCancellationRequested)
                return;

            availability = GetAvailability();
            if (availability != Availability.Ready)
            {
                confirmed = null;
                Render(null);
                return;
            }
            if (busy || (desired.HasValue && (!confirmed.HasValue || desired == confirmed)))
                return;

            busy = true;
            int revision = connectionRevision;
            Render(desired.HasValue ? "Сохраняем на гарнитуре…" : "Читаем таймер…");
            HeadsetAutoOffDelay? value = await autoOff.RequestAsync(desired, cancellation);
            busy = false;
            if (IsDisposed || cancellation.IsCancellationRequested)
                return;

            availability = GetAvailability();
            if (availability != Availability.Ready || revision != connectionRevision)
            {
                confirmed = null;
                Render(null);
                if (availability == Availability.Ready && MenuVisible)
                    await UpdateTimer(null);
                return;
            }

            confirmed = value;
            string status = value.HasValue ? null : "Гарнитура не ответила";
            if (desired.HasValue)
                status = desired == value ? "Таймер сохранён" : "Гарнитура не подтвердила настройку";
            Render(status);
            if (desired.HasValue && desired != value && !DropDown.Visible)
                MessageBox.Show(status, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private async Task CloseSynapse()
        {
            if (busy || cancellation.IsCancellationRequested)
                return;

            busy = true;
            ShowSynapseAction(NocturneSynapseState.Closing, "Закрываем Synapse…", "Ждём завершения процесса");
            Render(null);
            SynapseCloseResult result = await closeSynapse();
            busy = false;
            if (IsDisposed || cancellation.IsCancellationRequested)
                return;

            if (result.Success)
                await UpdateTimer(null);
            else
            {
                ShowSynapseAction(NocturneSynapseState.Error, result.Title, "Повторить попытку");
                Render(null);
            }
        }

        private void ShowSynapseAction(NocturneSynapseState state, string title, string detail)
        {
            synapseAction.State = state;
            synapseAction.Text = title;
            synapseAction.Detail = detail;
            synapseAction.AccessibleDescription = detail;
        }

        private void Render(string status)
        {
            bool ready = availability == Availability.Ready;
            bool synapse = availability == Availability.Synapse;
            if (!synapse && synapseAction.State != NocturneSynapseState.Action)
                ShowSynapseAction(NocturneSynapseState.Action, "Закрыть Synapse", "Таймер станет доступен");
            synapseAction.Available = synapse;
            synapseAction.Enabled = !busy;
            offlineNotice.Available = availability == Availability.Offline;

            TrailingText = ready && confirmed.HasValue ? HeadsetAutoOff.Label(confirmed.Value) : "—";
            AccessibleDescription = TrailingText;
            Invalidate();

            foreach (ToolStripItem item in DropDownItems)
            {
                if (!(item.Tag is HeadsetAutoOffDelay))
                    continue;
                ((ToolStripMenuItem)item).Checked = ready && confirmed == (HeadsetAutoOffDelay)item.Tag;
                item.Enabled = ready && confirmed.HasValue && !busy;
            }

            statusItem.Text = status ?? String.Empty;
            statusItem.Available = status != null;
        }
    }
}
