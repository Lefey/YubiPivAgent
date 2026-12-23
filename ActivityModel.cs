using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
internal enum EventCode { Signed,Denied,Timeout,WrongPin,Restricted,PinBlocked,Error,Paused,Resumed,Locked,CardInserted,CardRemoved,Unlocked,Started,Updated,Deleted,Imported,Disabled,Enabled,Changed }
internal sealed partial class Dashboard {
    internal static EventCode Code(string kind,string result){
        if(result.StartsWith("Incorrect",StringComparison.Ordinal))return EventCode.WrongPin;
        if(kind=="Lock"||kind=="Windows")return EventCode.Locked;
        if(kind=="SSH"&&result=="Disabled")return EventCode.Restricted;
        switch(result){
            case "OK":return kind=="PIN"?EventCode.Unlocked:EventCode.Signed;
            case "Cancelled":case "SessionChanged":return EventCode.Denied;
            case "Blocked":return EventCode.PinBlocked;
            case "Attached":return EventCode.CardInserted;
            case "Detached":return EventCode.CardRemoved;
            case "Device change":return EventCode.Changed;
            default:return Enum.TryParse(result,out EventCode value)&&Enum.IsDefined(typeof(EventCode),value)?value:EventCode.Error;
        }
    }
    static EventCode Code(string raw){
        var parts=raw.Split('\t');return parts.Length<4?EventCode.Error:Code(parts[1],parts[3]);
    }
    static int Group(EventCode code)=>code switch{
        EventCode.Error or EventCode.PinBlocked=>1,EventCode.Timeout=>2,EventCode.WrongPin=>3,
        EventCode.Denied=>4,EventCode.Restricted=>5,_=>0
    };
    static string LatestFailure(){
        var row=Audit.Rows.FirstOrDefault(r=>r.Split('\t').ElementAtOrDefault(1)=="SSH"&&Group(Code(r))!=0);
        return row?.Split('\t').ElementAtOrDefault(7)=="dismissed"?null:row;
    }
    static void DismissFailure(string row){
        int index=Audit.Rows.FindIndex(r=>ReferenceEquals(r,row));
        if(index<0)return;
        var fields=row.Split('\t');
        Array.Resize(ref fields,Math.Max(8,fields.Length));
        fields[6]=Code(row).ToString();fields[7]="dismissed";
        Audit.Rows[index]=string.Join("\t",fields);
        Audit.Revision++;Audit.Trim();
    }
    static string CsvField(string value){
        if(value.TrimStart().Length>0&&"=+-@".Contains(value.TrimStart()[0]))value="'"+value;
        return "\""+value.Replace("\"","\"\"")+"\"";
    }
    internal static void WriteCsv(Stream output,string[] headings,IEnumerable<string> rows){
        using var writer=new StreamWriter(output,new UTF8Encoding(true),4096,true);
        void Write(IEnumerable<string> cells)=>writer.WriteLine(string.Join(";",cells.Select(CsvField)));
        Write(headings.Concat(new[]{Dashboard.Local("V21_Result_code")}));
        foreach(var raw in rows)Write(Describe(raw).Concat(new[]{Code(raw).ToString()}));
    }
}
