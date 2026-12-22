using System;
using System.IO;
#if !QUEENS_NATIVE
using System.Windows.Forms;
#endif

namespace QueensMap {
sealed class MiniShortcut {
    public const Keys Default=Keys.Oemcomma;
#if !QUEENS_NATIVE
    readonly string path;
    public Keys Key {get;private set;}=Default;
    public string Caption=>Name(Key);
    public MiniShortcut(string directory) {
        path=Path.Combine(directory,"mini-key.txt");
        try {
            if(File.Exists(path) && int.TryParse(File.ReadAllText(path),out int code) && Name((Keys)code)!=null)
                Key=(Keys)code;
        } catch(IOException){}catch(UnauthorizedAccessException){}
    }
#endif
    public static string Name(Keys key) {
        if(key>=Keys.A && key<=Keys.Z && key!=Keys.M)return ((char)key).ToString();
        if(key>=Keys.F1 && key<=Keys.F11)return "F"+(key-Keys.F1+1);
        if(key>=Keys.D0 && key<=Keys.D9)return (key-Keys.D0).ToString();
        return key switch {
            Keys.Oemcomma=>"逗号  ,",Keys.OemPeriod=>"句号  .",Keys.OemQuestion=>"/",
            Keys.OemMinus=>"-",Keys.Oemplus=>"=",Keys.OemSemicolon=>";",Keys.OemQuotes=>"'",
            Keys.OemOpenBrackets=>"[",Keys.OemCloseBrackets=>"]",Keys.OemPipe=>"\\",
            _=>null
        };
    }
#if !QUEENS_NATIVE
    public bool Save(Keys key) {
        if(Name(key)==null)return false;
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path,((int)key).ToString());
            Key=key;return true;
        } catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}
    }
#endif
}
}
