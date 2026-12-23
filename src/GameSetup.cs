using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.Collections.Generic;
using Microsoft.Win32;

namespace Mulligan {
internal static class GameSetup {
    internal static string ConfigPath {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Blizzard","Hearthstone","log.config"); }
    }
    internal static bool Installed(string dir) {
        return !string.IsNullOrWhiteSpace(dir) && File.Exists(Path.Combine(dir,"Hearthstone.exe"));
    }
    internal static string Locate(string home) {
        string saved=Path.Combine(home,"game-path.txt");
        if(File.Exists(saved)) {
            string dir=File.ReadAllText(saved).Trim();
            if(Installed(dir)) return dir;
        }
        foreach(var game in Process.GetProcessesByName("Hearthstone")) {
            using(game) try {
                string dir=Path.GetDirectoryName(game.MainModule.FileName);
                if(Installed(dir)) return dir;
            } catch(InvalidOperationException) {} catch(System.ComponentModel.Win32Exception) {}
        }
        foreach(var view in new[]{RegistryView.Registry32,RegistryView.Registry64})
            using(var hive=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,view))
            using(var key=hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Hearthstone")) {
                string dir=key==null?null:key.GetValue("InstallLocation") as string;
                if(Installed(dir)) return dir;
            }
        foreach(var folder in new[]{Environment.SpecialFolder.ProgramFilesX86,Environment.SpecialFolder.ProgramFiles}) {
            var dir=Path.Combine(Environment.GetFolderPath(folder),"Hearthstone");
            if(Installed(dir)) return dir;
        }
        return null;
    }

    // Edit only the keys needed by our two log readers. Other trackers share this file.
    static bool SetSection(List<string> lines,string section) {
        bool changed=false;
        int i=lines.FindIndex(x=>x.Trim().Equals("["+section+"]",StringComparison.OrdinalIgnoreCase));
        if(i<0) {
            lines.Add("["+section+"]"); lines.Add("LogLevel=1"); lines.Add("FilePrinting=True");
            lines.Add("ConsolePrinting=False"); lines.Add("ScreenPrinting=False"); lines.Add("Verbose=True");
            return true;
        }
        var needed=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) {
            {"LogLevel","1"},{"FilePrinting","True"},{"Verbose","True"}
        };
        for(i++;i<lines.Count && !lines[i].TrimStart().StartsWith("[");i++) {
            int eq=lines[i].IndexOf('=');
            if(eq<0) continue;
            string name=lines[i].Substring(0,eq).Trim(),value;
            if(!needed.TryGetValue(name,out value)) continue;
            if(!lines[i].Substring(eq+1).Trim().Equals(value,StringComparison.OrdinalIgnoreCase)) {
                lines[i]=name+"="+value; changed=true;
            }
            needed.Remove(name);
        }
        lines.InsertRange(i,needed.Select(x=>x.Key+"="+x.Value));
        return changed || needed.Count>0;
    }
    public static bool EnableLogs(string path) {
        bool exists=File.Exists(path);
        var encoding=(Encoding)new UTF8Encoding(false,true);
        string before="";
        if(exists) using(var reader=new StreamReader(path,encoding,true)) {
            before=reader.ReadToEnd(); encoding=reader.CurrentEncoding;
        }
        string nl=before.Contains("\r\n") || before=="" ? "\r\n" : "\n";
        var lines=new List<string>();
        using(var reader=new StringReader(before)) {
            string line; while((line=reader.ReadLine())!=null) lines.Add(line);
        }
        bool edited=SetSection(lines,"Power");
        edited|=SetSection(lines,"Decks");
        if(!edited) return false;
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            File.WriteAllText(tmp,string.Join(nl,lines)+nl,encoding);
            if(exists) {
                if(File.ReadAllText(path)!=before) throw new IOException("日志设置正在被修改，请稍后刷新。");
                File.Replace(tmp,path,File.Exists(path+".mulligan.bak")?null:path+".mulligan.bak");
            } else File.Move(tmp,path);
        } finally { if(File.Exists(tmp)) File.Delete(tmp); }
        return true;
    }
}
}
