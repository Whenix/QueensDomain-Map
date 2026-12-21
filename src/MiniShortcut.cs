using System;
using System.IO;
using System.Windows.Forms;

namespace QueensMap {
sealed class MiniShortcut {
    public const Keys Default=Keys.Oemcomma;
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
    public static string Name(Keys key) {
        if(key>=Keys.A && key<=Keys.Z && key!=Keys.M || key>=Keys.F1 && key<=Keys.F11)return key.ToString();
        if(key>=Keys.D0 && key<=Keys.D9)return (key-Keys.D0).ToString();
        return key switch {
            Keys.Oemcomma=>"逗号  ,",Keys.OemPeriod=>"句号  .",Keys.OemQuestion=>"/",
            Keys.OemMinus=>"-",Keys.Oemplus=>"=",Keys.OemSemicolon=>";",Keys.OemQuotes=>"'",
            Keys.OemOpenBrackets=>"[",Keys.OemCloseBrackets=>"]",Keys.OemPipe=>"\\",
            _=>null
        };
    }
    public bool Save(Keys key) {
        if(Name(key)==null)return false;
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path,((int)key).ToString());
            Key=key;return true;
        } catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}
    }
}
}
