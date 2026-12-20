using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace QueensMap {
interface IGameAssets {
    IEnumerable<string> Paths {get;}
    bool Has(string key);
    int Length(string key);
    // When reusing a larger buffer, only the requested range is valid.
    byte[] Get(string key,int offset=0,int limit=int.MaxValue,byte[] reuse=null);
}

// UE 4.27, uncompressed entries with a full directory index.
sealed class GamePak : IGameAssets,IDisposable {
    readonly FileStream file;
    readonly Dictionary<string,(int offset,int length)> entries = new Dictionary<string,(int,int)>();
    public IEnumerable<string> Paths => entries.Keys;
    public bool Has(string key)=>entries.ContainsKey(key);
    public void Dispose() => file.Dispose();
    public static int I(byte[] a,int p) {
        if(p<0 || p>a.Length-4)throw new InvalidDataException("数据字段不完整。");
        return BitConverter.ToInt32(a,p);
    }
    public static float F(byte[] a,int p) {
        if(p<0 || p>a.Length-4)throw new InvalidDataException("坐标字段不完整。");
        return BitConverter.ToSingle(a,p);
    }
    public static string Str(byte[] a,ref int p,int end=int.MaxValue) {
        end=Math.Min(end,a.Length);
        if(p<0 || p>end-4)throw new InvalidDataException("地图字符串缺少长度。");
        int n=I(a,p); p+=4;
        if (n==0) return "";
        if (n < -100000 || n > 100000) throw new InvalidDataException("地图字符串长度异常。");
        int size=n<0?-2*n:n;
        if(size>end-p)throw new InvalidDataException("地图字符串不完整。");
        string s=n<0 ? Encoding.Unicode.GetString(a,p,size-2) : Encoding.UTF8.GetString(a,p,size-1);
        p+=size; return s;
    }
    byte[] Read(long offset,long length,byte[] reuse=null) {
        if(offset<0 || length<0 || length>128*1024*1024 || offset>file.Length-length)
            throw new InvalidDataException("地图数据范围不正确。");
        byte[] b=reuse!=null && reuse.Length>=length?reuse:new byte[(int)length];
        file.Position=offset;
        for(int p=0;p<length;) {
            int n=file.Read(b,p,(int)length-p);
            if(n==0) throw new EndOfStreamException(); p+=n;
        }
        return b;
    }
    public GamePak(string path) {
        file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        try {
            byte[] ft=Read(file.Length-221,221);
            if (ft[16]!=0 || I(ft,17)!=0x5a6f12e1 || I(ft,21)!=11)
                throw new InvalidDataException("游戏包格式不兼容，当前支持未加密的 Pak v11。请检查游戏和模组版本。");
            byte[] idx=Read(BitConverter.ToInt64(ft,25),BitConverter.ToInt64(ft,33));
            int cursor=0;
            Str(idx,ref cursor); cursor+=12;
            if (I(idx,cursor)!=0) cursor+=36;
            if(cursor<0 || cursor>idx.Length-48 || I(idx,cursor+4)==0) throw new InvalidDataException("找不到地图目录。");
            byte[] dir=Read(BitConverter.ToInt64(idx,cursor+8),BitConverter.ToInt64(idx,cursor+16));
            int start=cursor+48, p=4;
            for (int j=I(dir,0); j>0; --j) {
                string folder=Str(dir,ref p); int count=I(dir,p); p+=4;
                for (int i=0;i<count;i++) {
                    string name=Str(dir,ref p); int index=I(dir,p); p+=4;
                    if (index<0 || !folder.StartsWith("QueensDomain/Content/",StringComparison.Ordinal)) continue;
                    int e=start+index;
                    if(e<start || e>idx.Length-12)throw new InvalidDataException("地图目录项越界。");
                    if (I(idx,e)==unchecked((int)0xe0000000))
                        entries[folder+name]=(I(idx,e+4),I(idx,e+8));
                }
            }
        } catch { file.Dispose(); throw; }
    }
    public int Length(string key)=>entries.TryGetValue(key,out var entry)?entry.length:0;
    // Remember only the location of validated, uncompressed collision arrays.
    public (string path,long offset) Location(string key)=>(file.Name,(long)entries[key].offset+53);
    public byte[] Get(string key,int offset=0,int limit=int.MaxValue,byte[] reuse=null) {
        if(!entries.TryGetValue(key,out var entry)) throw new InvalidDataException("缺少可读地图数据 "+Path.GetFileName(key));
        if(offset<0 || offset>entry.length)throw new InvalidDataException("地图数据偏移无效。");
        if(reuse!=null && limit>entry.length-offset)throw new InvalidDataException("地图数据不完整。");
        return Read((long)entry.offset+53+offset,Math.Min(limit,entry.length-offset),reuse);
    }
}

}
