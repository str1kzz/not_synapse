using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace BarracudaOverlay
{
    internal sealed class LightingControl
    {
        private readonly string storagePath;
        private LightingSettings settings;
        private LightingSettings temporary;
        private readonly object storageLock = new object();
        private byte[] lastWrite;
        private bool createdFile;
        private string status = "Настройки применяются по кнопке «Сохранить».";
        private int displayOff;
        private int reportedBrightness = -1;
        private string backedUpReceiver;
        private LightingBackup backup;

        internal LightingControl() : this(null) { }

        internal LightingControl(string storagePath)
        {
            this.storagePath = storagePath ?? LightingSettings.PathOnDisk;
            settings = LightingSettings.Load(storagePath);
        }

        internal LightingSettings Saved { get { return Volatile.Read(ref settings); } }
        internal LightingSettings Current { get { return Volatile.Read(ref temporary) ?? Saved; } }

        internal void SetTemporary(LightingSettings value)
        {
            var next = value == null ? null : value.Copy();
            if (next != null) next.Normalize();
            Volatile.Write(ref temporary,next);
        }
        internal string Status { get { return Volatile.Read(ref status); } }
        internal int Brightness { get { return Volatile.Read(ref reportedBrightness); } }

        internal void Save(LightingSettings draft)
        {
            LightingSettings next = draft.Copy();
            next.Normalize();
            lock (storageLock)
            {
                bool create = !File.Exists(storagePath);
                lastWrite = next.Save(storagePath);
                createdFile = create;
                Volatile.Write(ref settings, next);
            }
        }

        internal bool RestoreSaved(LightingSettings old, LightingSettings expected)
        {
            lock (storageLock)
            {
                if (expected == null || !Object.ReferenceEquals(expected,Saved) || lastWrite == null) return false;
                try
                {
                    if (new FileInfo(storagePath).Length != lastWrite.Length ||
                        !File.ReadAllBytes(storagePath).SequenceEqual(lastWrite)) return false;
                    if (old != null) Save(old);
                    else
                    {
                        if (!createdFile) return false;
                        File.Delete(storagePath);
                        lastWrite = null;
                        createdFile = false;
                        Volatile.Write(ref settings,null);
                    }
                    return true;
                }
                catch (IOException) { return false; }
                catch (UnauthorizedAccessException) { return false; }
            }
        }

        internal void Report(string value) { Volatile.Write(ref status, value); }
        internal void ReportBrightness(int? value) { Volatile.Write(ref reportedBrightness, value ?? -1); }
        internal void DisplayChanged(bool off) { Volatile.Write(ref displayOff, off ? 1 : 0); }
        internal LightingBackup BackupFor(string receiver)
        {
            if (backup == null || !String.Equals(backedUpReceiver, receiver, StringComparison.OrdinalIgnoreCase))
            {
                backedUpReceiver = receiver;
                backup = new LightingBackup();
            }
            return backup;
        }

        internal void YieldToSynapse()
        {
            if (backup != null) backup.Yielded = true;
            ReportBrightness(null);
            Report("Подсветкой управляет Synapse. Для управления из оверлея закройте Synapse.");
        }
        internal bool Sleeping(LightingSettings value)
        {
            return (value.ScreenOff && Volatile.Read(ref displayOff) != 0) ||
                LightingSensors.IsIdle(value.IdleMinutes);
        }
    }

    internal sealed class LightingBackup
    {
        internal int? Brightness, Route;
        internal int? LastBrightness, LastRoute;
        internal bool RouteChanged, BrightnessChanged, Yielded;
    }

    internal sealed class LightingConnection : IDisposable
    {
        private readonly LightingControl controller;
        private readonly string receiver;
        private readonly LightingBackup backup;
        private readonly Stopwatch time = Stopwatch.StartNew();
        private readonly int[] frame = new int[6], previous = new int[6], screen = new int[9];
        private readonly Func<int, int> screenColor;
        private readonly SafeFileHandle receiverHandle;
        private readonly bool supportsVendorFrames;
        private SafeFileHandle lamp;
        private bool vendorFrames;
        private int frameBrightness;
        private LightingSettings applied;
        private LightingLayer[] layers;
        private BarracudaAudio.RenderMeter meter;
        private bool frameKnown, sleeping, animated;
        private bool usesAudio, usesScreen;
        private bool observed;
        private long nextFrame, nextScreen, nextMeter, retryAfter;
        private float peak;

        internal LightingConnection(LightingControl controller, string receiver, SafeFileHandle receiverHandle)
        {
            this.controller = controller;
            this.receiver = receiver;
            this.receiverHandle = receiverHandle;
            supportsVendorFrames = HeadsetLighting.SupportsVendorFrames(receiver, receiverHandle);
            backup = controller.BackupFor(receiver);
            screenColor = index => screen[index];
        }

        internal bool WantsFrames { get { return (lamp != null || vendorFrames) && animated && !sleeping && controller.Current == applied; } }
        internal bool NeedsRestore { get { return lamp != null || backup.BrightnessChanged || backup.RouteChanged; } }

        internal void Suspend()
        {
            DropLamp(false, () => false);
            applied = null;
            observed = false;
            controller.ReportBrightness(null);
            controller.Report("Ожидание связи с гарнитурой.");
        }

        internal void Update(Func<bool> current, Func<byte, int?> read, Func<byte, byte, bool> write)
        {
            LightingSettings settings = controller.Current;
            if (settings == null && observed && applied == null && !NeedsRestore && !vendorFrames) return;
            if (!current()) return;

            if (time.ElapsedMilliseconds < retryAfter) return;
            try
            {
                if (!observed)
                {
                    int? level = read(0x41);
                    controller.ReportBrightness(level.HasValue && level <= 100 ? level : null);
                    observed = level.HasValue;
                    if (observed && backup.Yielded)
                    {
                        // Synapse can be closed before it writes either setting. Keep our rollback
                        // value only when the device still holds what this connection applied.
                        int? route = backup.RouteChanged ? read(0x43) : (int?)0;
                        if (!route.HasValue || !current()) { observed = false; return; }
                        if (level != backup.LastBrightness)
                        {
                            backup.Brightness = null;
                            backup.BrightnessChanged = false;
                        }
                        if (route != backup.LastRoute)
                        {
                            backup.Route = null;
                            backup.RouteChanged = false;
                        }
                        backup.Yielded = false;
                    }
                    if (!observed) return;
                }
                if (settings == null)
                {
                    Restore(current,read,write);
                    controller.Report(NeedsRestore ? "Ожидание восстановления подсветки." : "Управление подсветкой отпущено.");
                    return;
                }
                if (settings.Owner != LightingOwner.Overlay)
                {
                    if (applied != settings)
                    {
                        Restore(current, read, write);
                        int route = settings.Owner == LightingOwner.Windows ? 0 : 1;
                        if (!SetVerified(0x43, 0xC3, route, current, read, write))
                            throw new IOException("Гарнитура не подтвердила передачу управления.");
                        applied = settings;
                    }
                    controller.Report(settings.Owner == LightingOwner.Windows ?
                        "Управление передано Windows Dynamic Lighting." : "Управление передано Razer Chroma.");
                    return;
                }

                int? switchState = read(0x40);
                if (!current()) return;
                if (switchState == null)
                    throw new IOException("Гарнитура не подтвердила состояние Chroma.");
                if (switchState == 0)
                {
                    DropLamp(false, current);
                    applied = null;
                    controller.Report("Chroma отключена на гарнитуре. Нажмите SmartSwitch трижды.");
                    return;
                }
                if (applied != settings)
                {
                    bool openTransport = lamp == null && !vendorFrames;
                    if (openTransport)
                    {
                        lamp = HeadsetLighting.OpenLamp(receiver);
                        vendorFrames = lamp == null && supportsVendorFrames;
                        if (lamp == null && !vendorFrames)
                            throw new IOException("Нет доступа к шести зонам подсветки.");
                    }

                    int desired = settings.Enabled ? settings.Brightness : 0;
                    if (vendorFrames)
                    {
                        frameBrightness = desired;
                        controller.ReportBrightness(null);
                    }
                    else
                    {
                        ConfigureLamp(openTransport, desired, current, read, write);
                    }

                    layers = settings.ActiveLayers;
                    var visible = layers.Where(layer => !layer.Hidden && layer.Zones != 0);
                    animated = settings.Enabled && visible.Any(layer => layer.Effect != LightingEffect.Static);
                    usesAudio = animated && visible.Any(layer => layer.Effect == LightingEffect.Audio || layer.Effect == LightingEffect.AudioPulse);
                    usesScreen = animated && visible.Any(layer => layer.Effect == LightingEffect.Ambient);
                    if (!usesAudio) CloseMeter();
                    frameKnown = false;
                    nextFrame = 0;
                    applied = settings;
                }
                // Zero device brightness alone may leave the autonomous effect visible.
                bool shouldSleep = !settings.Enabled || controller.Sleeping(settings);
                if (shouldSleep != sleeping) frameKnown = false;
                sleeping = shouldSleep;
                SendFrame(current);
                if (!frameKnown) return;
                controller.Report(!settings.Enabled ? "Чёрный кадр отправлен · яркость 0%." :
                    sleeping ? "Кольца выключены автоматически." : "Эффект отправлен · яркость " + settings.Brightness + "%.");
            }
            catch (Exception error)
            {
                if (!(error is IOException) && !(error is UnauthorizedAccessException) &&
                    !(error is System.ComponentModel.Win32Exception)) throw;
                Restore(current, read, write);
                controller.Report(error.Message);
                retryAfter = time.ElapsedMilliseconds + 2500;
            }
        }

        private void ConfigureLamp(bool openTransport, int brightness, Func<bool> current,
            Func<byte, int?> read, Func<byte, byte, bool> write)
        {
            if (!backup.Brightness.HasValue) backup.Brightness = read(0x41);
            if (!backup.Brightness.HasValue)
                throw new IOException("Исходная яркость не прочитана.");
            if (openTransport)
            {
                if (!backup.Route.HasValue) backup.Route = read(0x43);
                if (backup.Route != 0 && backup.Route != 1)
                    throw new IOException("Исходный режим подсветки не прочитан.");
                backup.RouteChanged = true;
                if (!SetVerified(0x43, 0xC3, 0, current, read, write))
                    throw new IOException("Гарнитура не подтвердила режим RGB.");
                backup.LastRoute = 0;
            }
            backup.BrightnessChanged = true;
            if (!SetVerified(0x41, 0xC1, brightness, current, read, write))
                throw new IOException("Гарнитура не подтвердила яркость.");
            backup.LastBrightness = brightness;
            controller.ReportBrightness(brightness);
            if (!current() || !HeadsetLighting.Control(lamp, false))
                throw new IOException("USB не принял управление цветом.");
        }

        internal void Animate(Func<bool> current)
        {
            if (!WantsFrames) return;
            try { SendFrame(current); }
            catch (IOException)
            {
                DropLamp(false, current);
                applied = null;
                retryAfter = time.ElapsedMilliseconds + 2500;
                controller.Report("Передача кадров прервана. Ожидание USB-приёмника…");
            }
        }

        private void SendFrame(Func<bool> current)
        {
            if ((lamp == null && !vendorFrames) || !current() || (frameKnown && !animated) || (frameKnown && sleeping))
                return;
            long now = time.ElapsedMilliseconds;
            if (frameKnown && now < nextFrame) return;
            if (sleeping)
                Array.Clear(frame, 0, frame.Length);
            else
            {
                if (usesScreen && now >= nextScreen)
                {
                    LightingSensors.SampleScreen(layers, screen);
                    nextScreen = now + 225;
                }
                if (usesAudio)
                {
                    if (meter == null && now >= nextMeter)
                    {
                        try { meter = BarracudaAudio.OpenRenderMeter(); }
                        catch (COMException) { }
                        nextMeter = now + 2500;
                    }
                    try { peak = meter == null ? 0 : meter.Peak(); }
                    catch (COMException) { CloseMeter(); }
                }
                LightingPatterns.Render(layers, now / 1000.0, peak, screenColor, frame);
            }
            nextFrame = now + 45;
            if (!frameKnown || !frame.SequenceEqual(previous))
            {
                if (!current()) return;
                bool sent = vendorFrames
                    ? HeadsetLighting.SetVendorFrame(receiverHandle, frame, frameBrightness)
                    : HeadsetLighting.SetFrame(lamp, frame);
                if (!sent)
                    throw new IOException("USB не принял кадр подсветки.");
                Array.Copy(frame, previous, frame.Length);
                frameKnown = true;
            }
        }

        private static bool SetVerified(byte property, byte command, int value, Func<bool> current,
            Func<byte, int?> read, Func<byte, byte, bool> write)
        {
            int? before = read(property);
            if (!before.HasValue || !current()) return false;
            if (before == value) return true;
            return write(command, (byte)value) && read(property) == value && current();
        }

        internal void Restore(Func<bool> current, Func<byte, int?> read, Func<byte, byte, bool> write)
        {
            DropLamp(true, current);
            CloseMeter();
            try
            {
                if (!current()) return;
                if (backup.BrightnessChanged && backup.Brightness.HasValue &&
                    SetVerified(0x41, 0xC1, backup.Brightness.Value, current, read, write))
                {
                    controller.ReportBrightness(backup.Brightness);
                    backup.BrightnessChanged = false;
                }
                if (backup.RouteChanged && backup.Route.HasValue &&
                    SetVerified(0x43, 0xC3, backup.Route.Value, current, read, write))
                    backup.RouteChanged = false;
                if (!backup.BrightnessChanged) backup.Brightness = null;
                if (!backup.RouteChanged) backup.Route = null;
            }
            catch (IOException) { }
            finally { applied = null; }
        }

        private void CloseMeter()
        {
            if (meter != null) meter.Dispose();
            meter = null;
            peak = 0;
        }

        private void DropLamp(bool autonomous, Func<bool> current)
        {
            vendorFrames = false;
            frameKnown = false;
            if (lamp == null) return;
            try { if (autonomous && current()) HeadsetLighting.Control(lamp, true); }
            finally { lamp.Dispose(); lamp = null; }
        }

        public void Dispose()
        {
            DropLamp(false, () => false);
            CloseMeter();
        }
    }

    internal static class LightingSensors
    {
        private static readonly Guid DisplayStatus = new Guid("2B84C20E-AD23-4DDF-93DB-05FFBD7EFCA5");

        internal static IntPtr RegisterDisplay(IntPtr window)
        {
            Guid setting = DisplayStatus;
            return RegisterPowerSettingNotification(window, ref setting, 0);
        }

        internal static void UnregisterDisplay(IntPtr notification)
        {
            if (notification != IntPtr.Zero) UnregisterPowerSettingNotification(notification);
        }

        internal static bool? ReadDisplay(int message, IntPtr reason, IntPtr data)
        {
            if (message != 0x218 || reason.ToInt64() != 0x8013 || data == IntPtr.Zero ||
                (Guid)Marshal.PtrToStructure(data, typeof(Guid)) != DisplayStatus || Marshal.ReadInt32(data, 16) != 4)
                return null;
            return Marshal.ReadInt32(data, 20) == 0;
        }

        internal static bool IsIdle(int minutes)
        {
            if (minutes <= 0) return false;
            var input = new LastInput { Size = 8 };
            return GetLastInputInfo(ref input) && IdleAfter(unchecked((uint)Environment.TickCount), input.Tick, minutes);
        }

        internal static bool IdleAfter(uint current, uint lastInput, int minutes)
        {
            uint elapsed = unchecked(current - lastInput);
            return minutes > 0 && elapsed <= Int32.MaxValue && elapsed >= (uint)minutes * 60000;
        }

        internal static void SampleScreen(LightingLayer[] layers, int[] samples)
        {
            Rectangle bounds = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
            IntPtr dc = GetDC(IntPtr.Zero);
            if (dc == IntPtr.Zero) return;
            try
            {
                foreach (int area in layers.Where(layer => !layer.Hidden && layer.Zones != 0 && layer.Effect == LightingEffect.Ambient)
                    .Select(layer => layer.Region).Distinct())
                {
                    int r = 0, g = 0, b = 0, count = 0;
                    for (int row = 1; row <= 3; row++)
                    for (int column = 1; column <= 3; column++)
                    {
                        int x = bounds.Left + bounds.Width * (area % 3 * 4 + column) / 12;
                        int y = bounds.Top + bounds.Height * (area / 3 * 4 + row) / 12;
                        uint pixel = GetPixel(dc, x, y);
                        if (pixel == UInt32.MaxValue) continue;
                        r += (int)(pixel & 255); g += (int)((pixel >> 8) & 255); b += (int)((pixel >> 16) & 255);
                        count++;
                    }
                    samples[area] = count == 0 ? 0 : ((r / count) << 16) | ((g / count) << 8) | (b / count);
                }
            }
            finally { ReleaseDC(IntPtr.Zero, dc); }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct LastInput { internal uint Size, Tick; }
        [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInput input);
        [DllImport("user32.dll")] private static extern IntPtr RegisterPowerSettingNotification(IntPtr window, ref Guid setting, int flags);
        [DllImport("user32.dll")] private static extern bool UnregisterPowerSettingNotification(IntPtr handle);
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
        [DllImport("gdi32.dll")] private static extern uint GetPixel(IntPtr dc, int x, int y);
    }
}
