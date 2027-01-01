using Microsoft.Win32.SafeHandles;
using System.Buffers.Binary;

namespace LagTrace;

// Windows storage properties only. No disk sectors, write access or serials.
internal sealed class DriveThermals {
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
    static extern uint QueryDosDevice(string? device,[Out] char[] buffer,int size);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
    static extern SafeFileHandle CreateFile(string path,uint access,uint share,nint security,uint mode,uint flags,nint template);
    [DllImport("kernel32.dll")]
    static extern bool DeviceIoControl(SafeFileHandle device,uint command,byte[] input,int length,
        [Out] byte[] output,int capacity,out int returned,nint async);
    // STORAGE_PROPERTY_ID: device, seek penalty, protocol-specific, device temperature.
    const uint Device=0,Seek=7,Protocol=50,Temperature=52;
    static int I32(ReadOnlySpan<byte> b,int offset)=>BinaryPrimitives.ReadInt32LittleEndian(b[offset..]);
    static ushort U16(ReadOnlySpan<byte> b,int offset)=>BinaryPrimitives.ReadUInt16LittleEndian(b[offset..]);
    static ReadOnlySpan<byte> Query(SafeFileHandle disk,uint property,byte[] output) {
        byte[] request=property==Protocol?new byte[48]:new byte[12];
        BitConverter.TryWriteBytes(request.AsSpan(),property);
        if(property==Protocol) {
            // NVMe log page 02h (SMART / Health Information), 512-byte payload.
            request[8]=3;request[12]=2;request[16]=2;request[24]=40;
            BitConverter.TryWriteBytes(request.AsSpan(28),512);
        }
        return DeviceIoControl(disk,0x2d1400,request,request.Length,output,output.Length,out int n,0)&&n>0&&n<=output.Length?
            output.AsSpan(0,n):ReadOnlySpan<byte>.Empty;
    }
    internal static int? Primary(ReadOnlySpan<byte> data) {
        if(data.Length<40||I32(data,0)<40||I32(data,4)<40||I32(data,4)>data.Length)return null;
        int count=U16(data,12);
        if(count>(data.Length-24)/16)return null;
        for(int i=0;i<count;i++) {
            int offset=24+16*i;
            if(U16(data,offset)!=0)continue;
            int c=U16(data,offset+2);
            return c is >0 and <=150?c:null;
        }
        return null;
    }
    internal static int? Smart(ReadOnlySpan<byte> data) {
        if(data.Length<48||I32(data,0)!=48||I32(data,4)!=48||I32(data,8)!=3||I32(data,12)!=2)return null;
        int offset=I32(data,24),size=I32(data,28);
        if(offset<40||size<3||size>data.Length-8||offset>data.Length-8-size)return null;
        int c=U16(data,8+offset+1)-273;
        return c is >0 and <=150?c:null;
    }
    internal static bool Solid(int bus,bool? seek)=>bus==17||(bus is 3 or 11&&seek==false);
    static int? ReadOne(string name,byte[] storage) {
        using var disk=CreateFile(@"\\.\"+name,0,3,0,3,0,0);
        if(disk.IsInvalid)return null;
        var descriptor=Query(disk,Device,storage);
        if(descriptor.Length<32||descriptor[8]!=0||descriptor[10]!=0)return null;
        int bus=I32(descriptor,28);
        bool? seek=null;
        if(bus is 3 or 11) {
            var penalty=Query(disk,Seek,storage);
            if(penalty.Length>=9)seek=penalty[8]!=0;
        }
        if(!Solid(bus,seek))return null;
        return Primary(Query(disk,Temperature,storage))??(bus==17?Smart(Query(disk,Protocol,storage)):null);
    }
    internal static int? Scan() {
        char[] names=new char[32768];
        uint n=QueryDosDevice(null,names,names.Length);
        if(n==0)return null;
        var storage=new byte[4096];
        int? highest=null;
        int disks=0;
        foreach(string name in new string(names,0,(int)n).Split('\0')) {
            if(!name.StartsWith("PhysicalDrive",StringComparison.OrdinalIgnoreCase)||
                !uint.TryParse(name.AsSpan(13),out uint index)||index>65535)continue;
            if(++disks>16)break;
            if(ReadOne(name,storage) is int temp)highest=Math.Max(highest??0,temp);
        }
        return highest;
    }

    long next;
    int? recent;
    public int? Read(long now,Func<int?>? sample=null) {
        if(now>=next) {
            recent=sample==null?Scan():sample();
            next=now+(recent==null?30000:10000);
        }
        return recent;
    }
}
