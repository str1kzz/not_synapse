using System;
using System.Globalization;
using System.Linq;
using System.Threading;

namespace BarracudaOverlay
{
    // Synapse 4 getMacroStorageInfo, 00AB revision 0100. All numbers are big endian.
    // Synapse's percentage includes reusable bytes. Keep immediately free space separate.
    internal sealed class BasiliskMacroStorage
    {
        internal readonly int MaxId;
        internal readonly uint Total,Available,Recyclable;
        internal uint Used { get { return Total-Available; } }
        internal string AfterReuse
        {
            get { return "С учётом повторного использования · "+
                ((Available+Recyclable)*100m/Total).ToString("F2",CultureInfo.GetCultureInfo("ru-RU"))+"%"; }
        }

        private BasiliskMacroStorage(byte[] data)
        {
            MaxId=(data[0]<<8)|data[1];
            Total=ReadSize(data,2);
            Available=ReadSize(data,6);
            Recyclable=ReadSize(data,10);
        }

        private static uint ReadSize(byte[] data,int index)
        {
            return ((uint)data[index]<<24) | ((uint)data[index+1]<<16) |
                ((uint)data[index+2]<<8) | data[index+3];
        }

        internal static BasiliskMacroStorage Read(BasiliskCharge.QuerySetting get,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var first=get(6,0x8e,14);
            if (first==null || first.Length!=14) return null;
            var result=new BasiliskMacroStorage(first);
            if (result.MaxId==0 || result.Total==0 || result.Available>result.Total ||
                result.Recyclable>result.Used) return null;
            token.ThrowIfCancellationRequested();
            var second=get(6,0x8e,14);
            token.ThrowIfCancellationRequested();
            return second!=null && first.SequenceEqual(second) ? result : null;
        }

        internal static string Size(uint bytes)
        {
            return bytes>0 && bytes%1024==0 ? (bytes/1024).ToString(CultureInfo.InvariantCulture)+" КиБ" :
                bytes.ToString("N0",CultureInfo.GetCultureInfo("ru-RU"))+" Б";
        }

        internal string Summary
        {
            get { return "Макросы · свободно "+Size(Available)+" из "+Size(Total); }
        }
        internal string Details
        {
            get { return "Общий объём    "+Size(Total)+"\r\nСвободно    "+Size(Available)+
                "\r\nЗанято    "+Size(Used)+"\r\nИз них помечено для повторного использования    "+Size(Recyclable)+
                "\r\n"+AfterReuse+"\r\n\r\nОбъём общий для всех слотов. Для загрузки нужно свободное место. " +
                "После удаления прошивка может пометить место для повторного использования."; }
        }
    }
}
