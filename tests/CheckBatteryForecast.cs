// Compile with the application sources and /main:CheckBatteryForecast. Uses only temporary histories.
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using BarracudaOverlay;

internal static class CheckBatteryForecast
{
    private static void Check(bool condition,string message)
    {
        if(!condition) throw new Exception(message);
    }

    private static void Seed(string folder,string series,DateTime last,int count,double minutes,int end)
    {
        var points=Enumerable.Range(0,count).Select(i=>String.Format(CultureInfo.InvariantCulture,"{0:o},1,{1:R},{2}",
            last.AddMinutes(i-count+1),minutes,end));
        File.WriteAllLines(Path.Combine(folder,series+".csv"),new[]{series+"-v1"}.Concat(points));
    }

    private static BatteryStatus Reading(int percent,bool charging)
    {
        return new BatteryStatus(percent,charging,"Demo",HeadsetLink.Connected);
    }

    private static void CurrentDirection(string folder,DateTime now)
    {
        var headset=new BatteryForecast(false,folder,()=>now);
        Check(BatteryTime.Compact(headset.ForDisplay(Reading(84,true)))=="Замер","New history can show measurement");
        Seed(folder,"battery-barracuda-discharge",now.AddHours(-2),5,5,80);
        Seed(folder,"battery-barracuda-charge",now.AddHours(-1),1,1,84);
        Seed(folder,"battery-basilisk-charge",now.AddHours(-1),5,1.4,94);
        headset=new BatteryForecast(false,folder,()=>now);
        var mouse=new BatteryForecast(true,folder,()=>now);

        var headsetStatus=headset.ForDisplay(Reading(84,true));
        var mouseStatus=mouse.ForDisplay(Reading(93,false));
        Check(headsetStatus.HasOtherForecastHistory && BatteryTime.Compact(headsetStatus)==null,
            "Headset hides discharge time while charging");
        Check(mouseStatus.HasOtherForecastHistory && BatteryTime.Compact(mouseStatus)==null &&
            !mouseStatus.RemainingMinutes.HasValue && BatteryTime.Detail(mouseStatus)=="Demo",
            "Mouse with charge history shows only percent while discharging");
        Check(BatteryTime.Compact(headset.ForDisplay(Reading(84,false)))=="↓ ≈ 7 ч" &&
            BatteryTime.Compact(mouse.ForDisplay(Reading(94,true)))=="↑ ≈ 9 мин",
            "Returning to a mode restores its saved forecast immediately");

        headset.Observe(Reading(84,true),"usb",false,TimeSpan.Zero);
        for(int i=1;i<=5;i++)
        {
            now=now.AddMinutes(1);
            headsetStatus=headset.Observe(Reading(84+i,true),"usb",false,TimeSpan.FromMinutes(i));
            Check(headsetStatus.RemainingMinutes.HasValue==(i==5) && !headsetStatus.ForecastIsFallback,
                "Only a complete current history displays a forecast");
        }
        Check(headset.Get(true).Points==5,"Preserved incomplete current history contributes to the forecast");
        var reopened=new BatteryForecast(false,folder,()=>now);
        var restored=reopened.ForDisplay(Reading(89,true));
        Check(!restored.ForecastIsFallback && restored.Charging && restored.RemainingMinutes==10,
            "Restart displays the stored current forecast immediately");
        string tray=BatteryTime.SharedTooltip(reopened.ForDisplay(Reading(94,true)),mouseStatus,false);
        Check(tray.Contains("94% ↑6 мин") && tray.EndsWith("Мышь 93%",StringComparison.Ordinal),
            "Tray shows the headset charging estimate and only the mouse percentage");

        reopened.Reset(true);
        var afterReset=reopened.ForDisplay(restored);
        Check(afterReset.HasOtherForecastHistory && BatteryTime.Compact(afterReset)==null &&
            !afterReset.RemainingMinutes.HasValue,"Reset drops queued estimates and keeps the other mode hidden");
        reopened.Reset(false);
        Check(BatteryTime.Compact(reopened.ForDisplay(afterReset))=="Замер","Explicit reset discards the saved forecast");
        Check(mouse.ForDisplay(Reading(94,true)).RemainingMinutes==9,"Separate device history survives resets");
        var noBatteryUse=Reading(94,false);
        noBatteryUse.ExternalPower=true;
        Check(BatteryTime.Compact(mouse.ForDisplay(noBatteryUse))==null,"USB power without charging shows no estimate");
        var disconnected=new BatteryStatus(null,false,"Нет связи",HeadsetLink.Disconnected);
        Check(mouse.ForDisplay(disconnected).RemainingMinutes==null,"A disconnected device shows no estimate");
        Check(mouse.ForDisplay(Reading(100,true)).RemainingMinutes==0,"Full remains full");
    }

    private static void OlderHistory(string folder,DateTime now)
    {
        Seed(folder,"battery-basilisk-discharge",now.AddDays(-31),5,10,75);
        var model=new BatteryForecast(true,folder,()=>now);
        var fallback=model.ForDisplay(Reading(94,false));
        Check(fallback.RemainingMinutes==940 && fallback.ForecastIsFallback && !fallback.Charging,
            "Older saved history survives restart and expiration of the recent window");

        model.Observe(Reading(94,false),"receiver",true,TimeSpan.Zero);
        for(int i=1;i<=6;i++)
        {
            now=now.AddMinutes(20);
            var status=model.Observe(Reading(94-i,false),"receiver",true,TimeSpan.FromMinutes(i*20));
            Check(status.ForecastIsFallback==(i<6),"Older estimate remains until five fresh points");
        }
        var stats=model.Get(false);
        Check(stats.Points==5 && stats.Count==5 && Math.Abs(stats.Rate-20)<.001,
            "Fresh estimate excludes the older intervals");
        var reopened=new BatteryForecast(true,folder,()=>now);
        Check(reopened.ForDisplay(Reading(88,false)).RemainingMinutes==1760,"Fresh estimate survives restart");
    }

    private static void DeleteEmptyFolder(string folder)
    {
        try { Directory.Delete(folder); }
        catch(IOException)
        {
            // Windows can briefly retain directory entries for files pending deletion.
            System.Threading.Thread.Sleep(100);
            Directory.Delete(folder);
        }
    }

    private static void Main()
    {
        var folder=Path.Combine(Path.GetTempPath(),"not-synapse-forecast-"+Guid.NewGuid().ToString("N"));
        var modes=Directory.CreateDirectory(Path.Combine(folder,"modes"));
        var older=Directory.CreateDirectory(Path.Combine(folder,"older"));
        try
        {
            var now=new DateTime(2026,12,31,15,0,0,DateTimeKind.Utc);
            CurrentDirection(modes.FullName,now);
            OlderHistory(older.FullName,now);
            Console.WriteLine("OK: both devices, direction changes, fresh and older histories, restart, reset and display labels");
        }
        finally
        {
            foreach(var fixture in new[]{modes,older})
            {
                foreach(var file in fixture.GetFiles()) file.Delete();
                DeleteEmptyFolder(fixture.FullName);
            }
            DeleteEmptyFolder(folder);
        }
    }
}
