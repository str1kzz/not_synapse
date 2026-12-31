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

    private static void OppositeDirection(string folder,DateTime now)
    {
        var headset=new BatteryForecast(false,folder,()=>now);
        Check(BatteryTime.Compact(headset.ForDisplay(Reading(84,true)))=="Замер","New history can show measurement");
        Seed(folder,"battery-barracuda-discharge",now.AddHours(-2),5,5,80);
        Seed(folder,"battery-barracuda-charge",now.AddHours(-1),1,1,84);
        Seed(folder,"battery-basilisk-charge",now.AddHours(-1),5,1.4,94);
        headset=new BatteryForecast(false,folder,()=>now);
        var mouse=new BatteryForecast(true,folder,()=>now);

        var headsetStatus=headset.ForDisplay(Reading(84,true));
        var mouseStatus=mouse.ForDisplay(Reading(94,false));
        Check(headsetStatus.Charging && !headsetStatus.ForecastCharging && headsetStatus.ForecastIsFallback &&
            BatteryTime.Compact(headsetStatus)=="↓ ≈ 7 ч" && BatteryTime.Detail(headsetStatus).Contains("до разряда"),
            "Headset shows saved discharge while charging");
        Check(!mouseStatus.Charging && mouseStatus.ForecastCharging && mouseStatus.ForecastIsFallback &&
            BatteryTime.Compact(mouseStatus)=="↑ ≈ 9 мин" && BatteryTime.Detail(mouseStatus).Contains("до 100%"),
            "Mouse shows saved charge while discharging");
        string tray=BatteryTime.SharedTooltip(headsetStatus,mouseStatus,false);
        Check(tray.Contains("84% ↓7 ч") && tray.Contains("94% ↑9 мин"),"Tray uses the forecast direction");

        headset.Observe(Reading(84,true),"usb",false,TimeSpan.Zero);
        for(int i=1;i<=5;i++)
        {
            now=now.AddMinutes(1);
            headsetStatus=headset.Observe(Reading(84+i,true),"usb",false,TimeSpan.FromMinutes(i));
            Check(headsetStatus.ForecastIsFallback==(i<5) && headsetStatus.ForecastCharging==(i==5),
                "Only a complete current history replaces the previous forecast");
        }
        Check(headset.Get(true).Points==5,"Preserved incomplete current history contributes to the forecast");
        var reopened=new BatteryForecast(false,folder,()=>now);
        var restored=reopened.ForDisplay(Reading(89,true));
        Check(!restored.ForecastIsFallback && restored.ForecastCharging && restored.RemainingMinutes==10,
            "Restart displays the stored current forecast immediately");

        reopened.Reset(true);
        var afterReset=reopened.ForDisplay(restored);
        Check(afterReset.ForecastIsFallback && !afterReset.ForecastCharging && afterReset.RemainingMinutes==445,
            "A queued estimate for a reset series switches to the other available direction");
        reopened.Reset(false);
        Check(BatteryTime.Compact(reopened.ForDisplay(afterReset))=="Замер","Explicit reset discards the saved forecast");
        Check(mouse.ForDisplay(Reading(94,false)).RemainingMinutes==9,"Separate device history survives resets");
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
        Check(fallback.RemainingMinutes==940 && fallback.ForecastIsFallback && !fallback.ForecastCharging,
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

    private static void Main()
    {
        var folder=Path.Combine(Path.GetTempPath(),"not-synapse-forecast-"+Guid.NewGuid().ToString("N"));
        var modes=Directory.CreateDirectory(Path.Combine(folder,"modes"));
        var older=Directory.CreateDirectory(Path.Combine(folder,"older"));
        try
        {
            var now=new DateTime(2026,12,31,15,0,0,DateTimeKind.Utc);
            OppositeDirection(modes.FullName,now);
            OlderHistory(older.FullName,now);
            Console.WriteLine("OK: both devices, direction changes, fresh and older histories, restart, reset and display labels");
        }
        finally
        {
            foreach(var fixture in new[]{modes,older})
            {
                foreach(var file in fixture.GetFiles()) file.Delete();
                fixture.Delete();
            }
            Directory.Delete(folder);
        }
    }
}
