using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

// PC/SC's upper 16 event bits count insertions/removals even if the card
// was removed and reinserted between two observations.
internal sealed class Hardware : IDisposable {
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Reader {
        [MarshalAs(UnmanagedType.LPWStr)] public string Name;
        public IntPtr User; public uint Current, Event, AtrSize;
        [MarshalAs(UnmanagedType.ByValArray,SizeConst=36)] public byte[] Atr;
    }
    [DllImport("winscard")] static extern int SCardEstablishContext(uint scope,IntPtr a,IntPtr b,out IntPtr ctx);
    [DllImport("winscard")] static extern int SCardReleaseContext(IntPtr ctx);
    [DllImport("winscard",CharSet=CharSet.Unicode)] static extern int SCardListReaders(IntPtr ctx,string groups,[Out] char[] names,ref uint size);
    [DllImport("winscard",CharSet=CharSet.Unicode)] static extern int SCardGetStatusChange(IntPtr ctx,uint timeout,[In,Out] Reader[] readers,uint count);
    IntPtr context;
    internal string Snapshot() {
        if(context==IntPtr.Zero && SCardEstablishContext(0,IntPtr.Zero,IntPtr.Zero,out context)!=0)return null;
        uint n=0;
        int rv=SCardListReaders(context,null,null,ref n);
        if(rv==unchecked((int)0x8010002e))return "";
        if(rv!=0 || n>65536){Dispose();return null;}
        var names=new char[n];
        if(SCardListReaders(context,null,names,ref n)!=0){Dispose();return null;}
        var readers=new string(names).Split(new[]{'\0'},StringSplitOptions.RemoveEmptyEntries)
            .OrderBy(x=>x,StringComparer.Ordinal).Select(x=>new Reader{Name=x,Atr=new byte[36]}).ToArray();
        if(readers.Length==0)return "";
        if(SCardGetStatusChange(context,0,readers,(uint)readers.Length)!=0){Dispose();return null;}
        return String.Join("|",readers.Select(r=>r.Name+":"+(r.Event & 0xffff007c).ToString("X")));
    }
    public void Dispose(){if(context!=IntPtr.Zero){SCardReleaseContext(context);context=IntPtr.Zero;}}
}

internal static class Desktop {
    [DllImport("user32",SetLastError=true)] static extern IntPtr OpenInputDesktop(uint flags,bool inherit,uint access);
    [DllImport("user32")] static extern bool CloseDesktop(IntPtr desk);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern bool GetUserObjectInformation(IntPtr handle,int index,System.Text.StringBuilder buf,uint size,out uint needed);
    internal static bool IsInteractive() {
        IntPtr desktop=OpenInputDesktop(0,false,1);
        if(desktop==IntPtr.Zero)return false;
        try {
            var name=new System.Text.StringBuilder(128);uint needed;
            return GetUserObjectInformation(desktop,2,name,256,out needed) && String.Equals(name.ToString(),"Default",StringComparison.OrdinalIgnoreCase);
        } finally {CloseDesktop(desktop);}
    }
}
