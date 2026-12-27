// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace Rech {
internal static class Login {
    const string Tray="--tray";
    const string Approval=@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder";
    static readonly string[] Names={"Речь.lnk","Rech.lnk"};

    internal sealed class State {
        public string Exe,Free;
        public readonly List<object> Tasks=new List<object>();
        public readonly List<string> Links=new List<string>();
        public bool Enabled,Blocked;
    }

    public static bool Read(string folder){return Inspect(folder).Enabled;}

    // Only called for an explicit change in Settings. Never register a task,
    // repair a disabled entry or fall back to another method after a denial.
    public static void Set(string folder,bool enabled){
        Apply(Inspect(folder),enabled);
        if(Read(folder)!=enabled)throw new InvalidOperationException();
    }

    internal static void Apply(State s,bool enabled){
        if(s.Enabled==enabled)return;
        if(enabled){
            if(s.Blocked)throw new UnauthorizedAccessException();
            if(!File.Exists(s.Exe))throw new FileNotFoundException();
            if(s.Tasks.Count!=0){
                dynamic task=s.Tasks[0];
                task.Enabled=true;
            }else{
                if(s.Free==null)throw new IOException();
                CreateLink(s.Free,s.Exe);
            }
        }else{
            // An upgrade can leave both generations of task or a shortcut.
            foreach(dynamic task in s.Tasks)if((bool)task.Enabled)task.Enabled=false;
            foreach(string path in s.Links){
                if(!MatchesLink(path,s.Exe))throw new IOException();
                File.Delete(path);
            }
        }
    }

    static State Inspect(string folder){
        if(string.IsNullOrWhiteSpace(folder))throw new ArgumentException("folder");
        var s=new State{Exe=Path.GetFullPath(Path.Combine(folder,"Rech.exe"))};
        using(var user=WindowsIdentity.GetCurrent()){
            dynamic service=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true));
            service.Connect();
            object root=service.GetFolder(@"\");
            CheckTask(s,root,"Rech-Logon-"+user.User.Value,user);
            CheckTask(s,root,"Rech - Local dictation - "+Environment.UserName,user);
        }
        string startup=Environment.GetFolderPath(Environment.SpecialFolder.Startup,
                                                  Environment.SpecialFolderOption.DoNotVerify);
        if(string.IsNullOrEmpty(startup))throw new DirectoryNotFoundException();
        using(var key=Registry.CurrentUser.OpenSubKey(Approval,false)){
            foreach(string name in Names){
                string path=Path.Combine(startup,name);
                if(!Present(path)){
                    // A removed shortcut can still have a disabled Startup Apps entry.
                    if(!Allowed(key,name))s.Blocked=true;
                    else if(s.Free==null)s.Free=path;
                    continue;
                }
                if(!MatchesLink(path,s.Exe))continue;
                if(!Allowed(key,name)){s.Blocked=true;continue;}
                s.Links.Add(path);
                s.Enabled=true;
            }
        }
        return s;
    }

    static void CheckTask(State s,object root,string name,WindowsIdentity user){
        dynamic task;
        // Only a missing task is absence. Access or service errors must not
        // turn into permission to add a second startup mechanism.
        try {task=((dynamic)root).GetTask(name);}
        catch(FileNotFoundException){return;}
        catch(COMException e){if(e.ErrorCode==unchecked((int)0x80070002))return;throw;}
        if((object)task==null || !Same((string)task.Name,name))return;
        dynamic definition=task.Definition;
        string account=definition.Principal.UserId;
        if(!CurrentUser(account,user))return;
        dynamic actions=definition.Actions;
        if((int)actions.Count!=1)return;
        dynamic action=actions[1]; // Task Scheduler collections are one-based.
        if((int)action.Type!=0 || !Matches((string)action.Path,(string)action.Arguments,s.Exe))return;
        dynamic triggers=definition.Triggers;
        bool atLogin=false;
        for(int i=1;i<=(int)triggers.Count;i++){
            dynamic trigger=triggers[i];
            if((int)trigger.Type!=9 || !(bool)trigger.Enabled)continue;
            string who=trigger.UserId;
            if(string.IsNullOrEmpty(who) || CurrentUser(who,user))atLogin=true;
        }
        if(!atLogin){s.Blocked=true;return;}
        s.Tasks.Add((object)task);
        if((bool)task.Enabled)s.Enabled=true;
    }

    static bool CurrentUser(string account,WindowsIdentity user){
        if(string.IsNullOrEmpty(account))return false;
        if(Same(account,user.User.Value) || Same(account,user.Name))return true;
        // An unqualified name alone cannot distinguish domain and local users.
        if(Same(account,@".\"+Environment.UserName))
            return Same(user.Name,Environment.MachineName+@"\"+Environment.UserName);
        if(!Same(account,Environment.UserName))return false;
        return user.User.Equals(new NTAccount(account).Translate(typeof(SecurityIdentifier)));
    }

    static bool Same(string a,string b){return string.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
    static bool Matches(string path,string args,string exe){
        if(string.IsNullOrEmpty(path) || args==null || args.Trim(' ','\t')!=Tray)return false;
        path=path.Trim(' ','\t');
        if(path.Length>=2 && path[0]=='"' && path[path.Length-1]=='"')path=path.Substring(1,path.Length-2);
        path=path.Replace('/','\\');
        // A relative action must never match by virtue of our working directory.
        if(!path.StartsWith(@"\\",StringComparison.Ordinal) &&
           !(path.Length>=3 && path[1]==':' && path[2]=='\\'))return false;
        try {return Same(Path.GetFullPath(path),exe);}
        catch(ArgumentException){return false;}
        catch(NotSupportedException){return false;}
        catch(PathTooLongException){return false;}
    }

    static bool Allowed(RegistryKey key,string name){
        if(key==null)return true;
        object value=key.GetValue(name,null,RegistryValueOptions.DoNotExpandEnvironmentNames);
        if(value==null)return true;
        byte[] data=value as byte[];
        if(data==null || data.Length<4)return false;
        uint state=BitConverter.ToUInt32(data,0);
        return state==2 || state==6; // Unknown states are not consent.
    }

    static bool Present(string path){
        try {File.GetAttributes(path);return true;}
        catch(FileNotFoundException){return false;}
        catch(DirectoryNotFoundException){return false;}
    }

    // Read the stored Unicode path without resolving, launching or updating the link.
    static bool MatchesLink(string path,string exe){
        if((File.GetAttributes(path)&(FileAttributes.Directory|FileAttributes.ReparsePoint))!=0)return false;
        var link=(IShellLinkW)new ShellLink();
        try {
            ((IPersistFile)link).Load(path,0); // STGM_READ
            var target=new StringBuilder(32768);
            var args=new StringBuilder(32768);
            link.GetPath(target,target.Capacity,IntPtr.Zero,4); // SLGP_RAWPATH
            link.GetArguments(args,args.Capacity);
            return Matches(target.ToString(),args.ToString(),exe);
        }finally{Marshal.ReleaseComObject(link);}
    }

    static void CreateLink(string path,string exe){
        // Save outside Startup and publish without overwriting a competing file.
        string temp=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".lnk");
        try {
            var link=(IShellLinkW)new ShellLink();
            try {
                link.SetPath(exe);
                link.SetArguments(Tray);
                link.SetWorkingDirectory(Path.GetDirectoryName(exe));
                ((IPersistFile)link).Save(temp,true);
            }finally{Marshal.ReleaseComObject(link);}
            if(!MatchesLink(temp,exe))throw new IOException();
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.Move(temp,path);
        }finally{File.Delete(temp);}
    }

    [ComImport,Guid("00021401-0000-0000-C000-000000000046")]
    class ShellLink {}
    [ComImport,Guid("000214F9-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellLinkW {
        void GetPath([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder path,int length,IntPtr data,uint flags);
        void GetIDList(); void SetIDList(); void GetDescription(); void SetDescription();
        void GetWorkingDirectory();
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string folder);
        void GetArguments([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder args,int length);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(); void SetHotkey(); void GetShowCmd(); void SetShowCmd();
        void GetIconLocation(); void SetIconLocation(); void SetRelativePath(); void Resolve();
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
    }
}
}
