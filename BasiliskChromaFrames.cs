using System;

namespace BarracudaOverlay
{
    // Pure frame generator. CUSTOM2 is row-major, with the wheel at [2,3]
    // and logo at [7,3]. The transport handles any SDK-specific byte order.
    internal static class BasiliskChromaFrames
    {
        internal const int Rows=9, Columns=7;
        // Saved order follows the preview, from the front left around the rim,
        // followed by the wheel and logo. The same mapping drives both views.
        internal const int RimCount=11, WheelLed=11, LogoLed=12, LedCount=13;
        // CUSTOM2 addresses on the 00AB receiver differ from the SDK's local 7 x 5 diagram.
        private static readonly int[] DeviceCells={14,28,42,49,13,34,48,20,57,59,61,17,52};
        internal static int LedCell(int led) { return DeviceCells[led]; }

        // Spatial effects use the physical outline, not the SDK's address order.
        private static readonly int[] OutlineCells={14,28,35,42,49,59,55,48,41,34,20,17,52};
        internal static int[] MapEffect(int[] grid)
        {
            var frame=(int[])grid.Clone();
            for (int i=0;i<LedCount;i++) frame[DeviceCells[i]]=grid[OutlineCells[i]];
            return frame;
        }

        internal static int[] TestLed(int led)
        {
            if (led<0 || led>=LedCount) throw new ArgumentOutOfRangeException("led");
            var frame=new int[Rows*Columns];
            frame[LedCell(led)]=0xffffff;
            return frame;
        }

        internal static int[] RenderLeds(int[] colors,int brightness)
        {
            if (colors==null || colors.Length!=LedCount)
                throw new ArgumentException("Для Basilisk нужны цвета всех 13 светодиодов.","colors");
            var frame=new int[Rows*Columns];
            double level=Unit(brightness/100.0);
            for (int i=0;i<LedCount;i++) frame[LedCell(i)]=Scale(colors[i],level);
            return frame;
        }

        private const double Turn=2*Math.PI;
        private static readonly int[] Spectrum={
            0xff2241,0xff8214,0xffdd13,0x68ff22,0x11edac,
            0x11cfff,0x305bff,0x8233ff,0xe831fa,0xff277c
        };

        private static double Unit(double value)
        {
            return value>0 ? Math.Min(1,value) : 0;
        }

        private static double Smooth(double value)
        {
            double t=Unit(value);
            return t*t*(3-2*t);
        }

        private static double Pulse(double cycles)
        {
            return .5+.5*Math.Cos(Turn*cycles);
        }

        private static int Channel(int rgb,int shift,double scale)
        {
            return (int)(((rgb>>shift)&255)*scale+.5);
        }

        private static int Scale(int rgb,double scale)
        {
            return (Channel(rgb,16,scale)<<16) | (Channel(rgb,8,scale)<<8) | Channel(rgb,0,scale);
        }

        private static int Blend(int a,int b,double t)
        {
            int r=(int)((a>>16)*(1-t)+(b>>16)*t+.5);
            int g=(int)(((a>>8)&255)*(1-t)+((b>>8)&255)*t+.5);
            int blue=(int)((a&255)*(1-t)+(b&255)*t+.5);
            return (r<<16) | (g<<8) | blue;
        }

        private static int Rainbow(double seconds)
        {
            double position=(seconds%12)/12*Spectrum.Length;
            int index=(int)position;
            return Blend(Spectrum[index],Spectrum[(index+1)%Spectrum.Length],Smooth(position-index));
        }

        private static double Response(double age,double fade)
        {
            if (!(age>=0 && age<.15+fade)) return 0;
            return age<.15 ? Smooth(age/.15) : 1-Smooth((age-.15)/fade);
        }

        private static int Fire(int x,double height,double time,int? tint)
        {
            // Different spatial frequencies form tongues rising from the rear edge.
            double heat=Unit(.87-.53*height+
                .15*Math.Sin(Turn*(.41*time-.82*height+.08*x))+
                .11*Math.Sin(Turn*(.68*time-1.6*height-.13*x))+
                .06*Math.Sin(Turn*(.93*time-.24*x+.27*height)));
            if (tint.HasValue)
            {
                int baseColor=tint.Value;
                return heat<.65 ? Scale(baseColor,.12+.88*Smooth(heat/.65)) :
                    Blend(baseColor,0xffffff,.48*Smooth((heat-.65)/.35)*((baseColor==0) ? 0 : 1));
            }
            return heat<.52 ? Blend(0x430400,0xe83702,Smooth(heat/.52)) :
                Blend(0xe83702,0xffb52c,Smooth((heat-.52)/.48));
        }

        internal static int[] Render(string effect,int rgb,int brightness,double seconds,float peak,
            double clickAge,double wheelAge,int direction,int? flameColor=null)
        {
            var frame=new int[Rows*Columns];
            double level=Unit(brightness/100.0);
            if (!(seconds>=0 && seconds<double.MaxValue/16)) seconds=0;
            rgb&=0xffffff;
            switch (effect)
            {
                case "static": break;
                case "spectrum": rgb=Rainbow(seconds); break;
                case "breathing": level*=.025+.975*Pulse(seconds/3.8); break;
                case "reactive": level*=Response(clickAge,1.1); break;
                case "wave": case "starlight": case "fire": case "audio": case "ripple": break;
                default: throw new ArgumentException("Неизвестный эффект подсветки Basilisk.","effect");
            }
            if (level==0) return frame;
            double audio=Unit(peak);
            for (int i=0;i<frame.Length;i++)
            {
                int row=i/Columns, x=i%Columns-3;
                double height=(8-row)/8.0;
                double intensity=level;
                int color=rgb;
                switch (effect)
                {
                    case "wave":
                        // Clockwise from the top of the perimeter. The centre has no angular position.
                        double angle=Math.Atan2(direction<0 ? -x : x,4-row)/Turn;
                        double crest=x==0 && row==4 ? .5 : Pulse(seconds/3.6-angle);
                        intensity*=.10+.90*crest*crest;
                        color=Blend(rgb,((rgb&255)<<16)|(rgb>>8),.42*(1-crest));
                        break;
                    case "fire":
                        color=Fire(x,height,seconds,flameColor);
                        break;
                    case "starlight":
                        // Stable phases keep twinkles independent of frame rate and call order.
                        double period=3.1+(i*37%61)*.04;
                        double star=Pulse(seconds/period+i*.61803398875);
                        intensity*=.015+.985*Math.Pow(star,7);
                        break;
                    case "audio":
                        // A soft meter grows from the back towards the wheel.
                        intensity*=.22*audio+.78*Smooth((audio-.65*height)/.35);
                        break;
                    case "ripple":
                        double distance=Math.Sqrt(x*x+(row-2)*(row-2));
                        intensity*=Response(wheelAge-.105*distance,.51);
                        break;
                }
                frame[i]=Scale(color,intensity);
            }
            return frame;
        }
    }
}
