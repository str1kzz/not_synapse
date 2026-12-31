using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace BarracudaOverlay
{
    // Detached snapshot. The presentation layer can use the same estimate as the two watchers.
    internal sealed class BatteryStatistics
    {
        internal int Points, Count;
        internal double Rate, EarlyRate, LateRate;
        internal DateTime? LastUtc;
        internal double[] Rates = new double[0];
        internal bool Charging;
        internal bool UsesOlderIntervals;
        internal bool HasEstimate { get { return Points>=5 && Rate>0; } }

        internal int? Estimate(int percent)
        {
            if(percent<0 || percent>100) return null;
            int remaining=Charging ? 100-percent : percent;
            if(remaining==0) return 0;
            if(!HasEstimate) return null;
            double minutes=remaining*Rate;
            if(Charging && EarlyRate>0 && LateRate>0)
                minutes=Math.Max(0,80-percent)*EarlyRate+Math.Min(20,remaining)*LateRate;
            return minutes<10 ? (int)Math.Ceiling(minutes) :
                (int)Math.Round(minutes/5,MidpointRounding.AwayFromZero)*5;
        }
    }

    internal sealed class BatteryForecast
    {
        private const int Limit=120;
        private static readonly TimeSpan RecentHistory=TimeSpan.FromDays(30);
        private sealed class Sample
        {
            internal DateTime Time;
            internal int Points, End;
            internal double Minutes;
            internal double Rate { get {return Minutes/Points;} }
        }

        private sealed class Series
        {
            internal readonly string FileName, Header;
            internal readonly bool Charging;
            internal readonly List<Sample> Items=new List<Sample>();
            internal string Error;
            internal bool Blocked;

            internal Series(string folder,bool mouse,bool charging)
            {
                Charging=charging;
                string name="battery-"+(mouse?"basilisk":"barracuda")+(charging?"-charge":"-discharge");
                FileName=Path.Combine(folder,name+".csv");
                Header=name+"-v1";
            }

            internal void Trim(DateTime now)
            {
                Items.RemoveAll(s=>s.Time>now);
                if(Items.Count>Limit) Items.RemoveRange(0,Items.Count-Limit);
            }

            private static double Average(Sample[] values)
            {
                if(values.Length==0) return 0;
                // Limit the influence of a stalled gauge without altering the measured graph.
                double median=0;
                if(values.Length>=5)
                {
                    var ordered=values.Select(s=>s.Rate).OrderBy(n=>n).ToArray();
                    median=(ordered[(ordered.Length-1)/2]+ordered[ordered.Length/2])/2;
                }
                double total=0,weights=0,freshness=1;
                for(int i=values.Length-1;i>=0;i--)
                {
                    var item=values[i];
                    double rate=median==0?item.Rate:Math.Max(median*.5,Math.Min(median*2,item.Rate));
                    double weight=freshness*item.Points;
                    total+=rate*weight;
                    weights+=weight;
                    freshness*=.96;
                }
                return total/weights;
            }

            internal BatteryStatistics Snapshot(DateTime now)
            {
                Trim(now);
                var recent=Items.Where(s=>now-s.Time<=RecentHistory).ToArray();
                bool useOlder=recent.Length<Items.Count && recent.Sum(s=>s.Points)<5;
                var values=useOlder?Items.ToArray():recent;
                var result=new BatteryStatistics {
                    Charging=Charging, Count=values.Length, Points=values.Sum(s=>s.Points),
                    LastUtc=values.Length==0?(DateTime?)null:values[values.Length-1].Time,
                    Rate=Average(values), Rates=values.Select(s=>s.Rate).ToArray(), UsesOlderIntervals=useOlder
                };
                if(Charging && result.Points>=6)
                {
                    // A crossing interval contributes only to the overall rate.
                    var early=values.Where(s=>s.End<=80).ToArray();
                    var late=values.Where(s=>s.End-s.Points>=80).ToArray();
                    if(early.Sum(s=>s.Points)>=3 && late.Sum(s=>s.Points)>=3)
                    {
                        result.EarlyRate=Average(early);
                        result.LateRate=Average(late);
                    }
                }
                return result;
            }

            internal bool Plausible(int points,double minutes)
            {
                return points>=1 && points<=3 &&
                    minutes>=points*(Charging ? .25 : 1) && minutes<=points*(Charging ? 20 : 240);
            }

            private Sample Parse(string line,bool legacy)
            {
                var fields=line.Split(',');
                int points,end=-1;
                double minutes;
                DateTime time;
                if(fields.Length!=(legacy?3:4) ||
                    !DateTime.TryParseExact(fields[0],"o",CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out time) ||
                    time.Kind!=DateTimeKind.Utc ||
                    !int.TryParse(fields[1],NumberStyles.None,CultureInfo.InvariantCulture,out points) ||
                    !double.TryParse(fields[2],NumberStyles.Float,CultureInfo.InvariantCulture,out minutes) ||
                    !Plausible(points,minutes)) return null;
                if(legacy)
                {
                    if(minutes<2*points || minutes>180*points) return null;
                }
                else if(!int.TryParse(fields[3],NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out end) ||
                    (Charging ? end<points || end>100 : end< -1 || end>100-points)) return null;
                return new Sample {Time=time,Points=points,Minutes=minutes,End=end};
            }

            internal bool Read(string file,DateTime now,string receiver=null)
            {
                bool legacy=receiver!=null;
                try
                {
                    using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
                    using(var reader=new StreamReader(stream))
                    {
                        if(stream.Length>(legacy?8192:32768)) throw new InvalidDataException();
                        string header=reader.ReadLine();
                        if(legacy && !String.Equals(header,receiver,StringComparison.OrdinalIgnoreCase)) return false;
                        if(!legacy && header!=Header) throw new InvalidDataException();
                        string line;
                        while((line=reader.ReadLine())!=null)
                        {
                            var s=Parse(line,legacy);
                            if(s==null || Items.Count!=0 && s.Time<=Items[Items.Count-1].Time)
                            {
                                if(!legacy) throw new InvalidDataException();
                                continue;
                            }
                            Items.Add(s);
                        }
                        Trim(now);
                        return true;
                    }
                }
                catch(Exception e)
                {
                    if(!(e is IOException || e is UnauthorizedAccessException || e is InvalidDataException)) throw;
                    Items.Clear();
                    Blocked=true;
                    Error="Не удалось прочитать "+Path.GetFileName(file)+". Проверьте файл или сбросьте эту историю.";
                    return false;
                }
            }

            internal void Save(bool reset=false)
            {
                if(Blocked && !reset) return;
                string temp=FileName+"."+Guid.NewGuid().ToString("N")+".tmp";
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(FileName));
                    using(var output=new StreamWriter(new FileStream(temp,FileMode.CreateNew,FileAccess.Write)))
                    {
                        output.WriteLine(Header);
                        if(!reset)
                            foreach(var s in Items)
                                output.WriteLine(String.Format(CultureInfo.InvariantCulture,"{0:o},{1},{2:R},{3}",
                                    s.Time,s.Points,s.Minutes,s.End));
                    }
                    if(File.Exists(FileName)) File.Replace(temp,FileName,null);
                    else File.Move(temp,FileName);
                    Error=null;
                    Blocked=false;
                }
                catch(Exception e)
                {
                    if(!(e is IOException || e is UnauthorizedAccessException)) throw;
                    Error="Не удалось сохранить "+Path.GetFileName(FileName)+". Проверьте доступ к папке.";
                    if(reset) throw new IOException(Error,e);
                }
                finally
                {
                    try {if(File.Exists(temp)) File.Delete(temp);}
                    catch(IOException) {}
                    catch(UnauthorizedAccessException) {}
                }
            }
        }

        private readonly object gate=new object();
        private readonly Series charge,discharge;
        private readonly Func<DateTime> utcNow;
        private string legacyFile;
        private string source;
        private bool sparse;
        private Series current;
        private int lastPercent;
        private DateTime lastTime;
        private TimeSpan lastUptime;
        private TimeSpan? boundary;

        internal BatteryForecast(bool mouse,string folder=null)
            : this(mouse,folder,()=>DateTime.UtcNow) {}

        internal BatteryForecast(bool mouse,string folder,Func<DateTime> clock)
        {
            utcNow=clock;
            folder=folder??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "PeripheralBatteryOverlay");
            charge=new Series(folder,mouse,true);
            discharge=new Series(folder,mouse,false);
            if(File.Exists(charge.FileName)) charge.Read(charge.FileName,utcNow());
            if(File.Exists(discharge.FileName)) discharge.Read(discharge.FileName,utcNow());
            else if(!mouse) legacyFile=Path.Combine(folder,"razer-discharge.csv");
        }

        internal string Error {get {lock(gate) return discharge.Error??charge.Error;}}

        internal string ErrorFor(bool charging)
        {
            lock(gate) return (charging?charge:discharge).Error;
        }

        // Use the current histories even if a reading arrived without a forecast or was queued before a reset.
        internal BatteryStatus ForDisplay(BatteryStatus reading)
        {
            lock(gate) return WithForecast(reading,utcNow());
        }

        private BatteryStatus WithForecast(BatteryStatus reading,DateTime now)
        {
            if(reading==null || !reading.CanEstimate)
                return reading==null?null:reading.WithRemainingMinutes(null);
            int percent=reading.Percent.Value;
            var active=(reading.Charging?charge:discharge).Snapshot(now);
            int? minutes=active.Estimate(percent);
            if(minutes.HasValue)
                return reading.WithRemainingMinutes(minutes,active.Charging,active.UsesOlderIntervals && minutes.Value>0);

            var previous=(reading.Charging?discharge:charge).Snapshot(now);
            return previous.HasEstimate
                ? reading.WithRemainingMinutes(previous.Estimate(percent),previous.Charging,true)
                : reading.WithRemainingMinutes(null);
        }

        internal BatteryStatistics Get(bool charging)
        {
            lock(gate) return (charging?charge:discharge).Snapshot(utcNow());
        }

        internal void Reset(bool charging)
        {
            lock(gate)
            {
                var s=charging?charge:discharge;
                // An empty file is the durable marker that suppresses legacy re-import.
                s.Save(true);
                s.Items.Clear();
                if(!charging) legacyFile=null;
                if(current==s) Pause();
            }
        }

        internal void Pause()
        {
            lock(gate)
            {
                current=null;
                source=null;
                boundary=null;
            }
        }

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool QueryUnbiasedInterruptTime(out ulong ticks);

        internal BatteryStatus Observe(BatteryStatus reading,string source,bool sparse=false)
        {
            ulong ticks;
            if(QueryUnbiasedInterruptTime(out ticks)) return Observe(reading,source,sparse,TimeSpan.FromTicks((long)ticks));
            Pause();
            return ForDisplay(reading);
        }

        internal BatteryStatus Observe(BatteryStatus reading,string source,bool sparse,TimeSpan uptime)
        {
            lock(gate)
            {
                if(reading==null || !reading.CanEstimate || String.IsNullOrWhiteSpace(source))
                {
                    Pause();
                    return WithForecast(reading,utcNow());
                }
                DateTime now=utcNow();
                if(legacyFile!=null)
                {
                    if(!File.Exists(legacyFile)) legacyFile=null;
                    else if(!discharge.Blocked && discharge.Read(legacyFile,now,source))
                    {
                        legacyFile=null;
                        discharge.Save();
                    }
                }
                var series=reading.Charging?charge:discharge;
                int percent=reading.Percent.Value;
                int delta=(percent-lastPercent)*(reading.Charging?1:-1);
                var elapsed=uptime-lastUptime;
                double maxGap=sparse?(reading.Charging?20:180):2;
                if(current!=series || this.sparse!=sparse ||
                    !String.Equals(this.source,source,StringComparison.OrdinalIgnoreCase) || delta<0 || delta>3 ||
                    elapsed<TimeSpan.Zero || elapsed.TotalMinutes>maxGap || now<lastTime ||
                    Math.Abs((now-lastTime-elapsed).TotalSeconds)>30)
                    Pause();

                if(current!=null && delta>0)
                {
                    if(boundary.HasValue)
                    {
                        double minutes=(uptime-boundary.Value).TotalMinutes;
                        series.Trim(now);
                        if(!series.Blocked && series.Plausible(delta,minutes) &&
                            (series.Items.Count==0 || series.Items[series.Items.Count-1].Time<now))
                        {
                            series.Items.Add(new Sample {Time=now,Points=delta,Minutes=minutes,End=percent});
                            series.Trim(now);
                            if(series==discharge) legacyFile=null;
                            series.Save();
                        }
                    }
                    // The initial percentage may be half spent. Time only complete intervals.
                    boundary=uptime;
                }
                current=series;
                this.source=source;
                this.sparse=sparse;
                lastTime=now;
                lastUptime=uptime;
                lastPercent=percent;
                return WithForecast(reading,now);
            }
        }
    }
}
