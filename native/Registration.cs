// Windows file transaction for MCP registration. No elevation, shell commands or policy changes.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Security.Cryptography;
using Microsoft.Win32;

internal static class Registration
{
    static readonly Encoding Utf8 = new UTF8Encoding(false,true);
    static readonly string Root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\.."));
    const string Name = "antigravity-computer-use";
    const int LowIntegrityExitCode = 12;
    static string Local(string path) { return Path.Combine(Root,path); }
    static byte[] Read(string path) { return File.Exists(path) ? File.ReadAllBytes(path) : null; }
    static bool Same(byte[] a, byte[] b) { return a == null ? b == null : b != null && a.SequenceEqual(b); }
    // Exact releases only. The owner marker is checked separately.
    static bool PreviousSkill(byte[] bytes)
    {
        using(var hash=SHA256.Create())
        {
            var digest=BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-","");
            return digest=="2C1EBC0AB0A9C77C5AB0E959536292FA566EA96B6A48019F26B0172B0675964B" ||
                   digest=="00C5D5127018CC51F2E71553C16AD4325B8B36B8B565175FD2C0C0B952FC1A58" ||
                   digest=="79F2BE4B8B1A55E32EC31A67DAD4F76857A919BFC5CCE15A59776841090746FF" ||
                   digest=="AAEF00CD608B195F75DE564AAF8D1FEF84351CFE4D49D2A8C322FA3C52873D3E";
        }
    }
    static void Require(bool ok,string message) { if(!ok) throw new InvalidOperationException(message); }
    static void NewFile(string path,byte[] bytes)
    {
        using (var output = new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
        { output.Write(bytes,0,bytes.Length); output.Flush(true); }
    }
    static void Folder(string path)
    {
        var info = Directory.CreateDirectory(path);
        Require((info.Attributes & FileAttributes.ReparsePoint) == 0,"Refusing a linked settings folder: " + path);
    }
    static byte[] Plan(string action, byte[] original)
    {
        // Pass config through private pipes only. The JS process does not write to the user's config.
        var start = new ProcessStartInfo(Local(@"runtime\node.exe"), "\"" + Local(@"scripts\register.mjs") + "\" plan " + action)
        {
            WorkingDirectory=Root, UseShellExecute=false, CreateNoWindow=true,
            RedirectStandardInput=true, RedirectStandardOutput=true, StandardOutputEncoding=Utf8
        };
        start.EnvironmentVariables.Remove("NODE_OPTIONS");
        start.EnvironmentVariables.Remove("NODE_PATH");
        using(var p=Process.Start(start))
        {
            var result=p.StandardOutput.ReadToEndAsync();
            using(var input=p.StandardInput.BaseStream)
                if(original!=null) input.Write(original,0,original.Length);
            if(!p.WaitForExit(15000)) { p.Kill(); throw new TimeoutException("Configuration check timed out."); }
            Require(p.ExitCode==0,"Configuration check failed. No changes made.");
            var value=result.Result;
            if(value=="unchanged") return null;
            Require(value.StartsWith("{") && value.EndsWith("}\n"),"Invalid configuration planner output.");
            return Utf8.GetBytes(value);
        }
    }
    static void Register(string[] args)
    {
        Require(args.Length>=1 && (args[0]=="install" || args[0]=="uninstall"),"Specify install or uninstall.");
        bool install=args[0]=="install";
        var scope="global";
        var workspace=Environment.CurrentDirectory;
        for(int i=1;i<args.Length;i+=2)
        {
            Require(i+1<args.Length,"Option value missing.");
            switch(args[i].ToLowerInvariant())
            {
                case "-scope": scope=args[i+1].ToLowerInvariant(); break;
                case "-workspace": workspace=Path.GetFullPath(args[i+1]); break;
                default: throw new ArgumentException("Unknown option.");
            }
        }
        Require(scope=="global" || (scope=="workspace" && Directory.Exists(workspace)),"Invalid scope or missing workspace.");
        var settings=scope=="global" ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),@".gemini\config") : Path.Combine(workspace,".agents");
        var config=Path.Combine(settings,"mcp_config.json");
        var parent=Path.Combine(settings,"skills");
        var folder=Path.Combine(parent,Name);
        var skill=Path.Combine(folder,"SKILL.md");
        var marker=Path.Combine(folder,".cua-install");
        var owner=Utf8.GetBytes(Local(@"src\server.mjs"));
        var source=File.ReadAllBytes(Local(@"skills\"+Name+@"\SKILL.md"));
        if(install)
        {
            Require(Environment.Is64BitOperatingSystem && Environment.Is64BitProcess,"Requires Windows x64.");
            Require(Convert.ToInt32(Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full","Release",0))>=528040,"Requires .NET Framework 4.8.");
            foreach(var path in PackageIntegrity.Paths())
                Require(File.Exists(Local(path)),"Missing component: "+path);
            foreach(var path in new[]{@"src\server.mjs",@"runtime\node_modules\@deepseek-ai\dsh\lib\bin.js"})
                Require(File.Exists(Local(path)),"Missing component: "+path);
            PackageIntegrity.Repair(Root);
        }
        else if(!Directory.Exists(settings)) return;
        Folder(settings);
        var backups=Path.Combine(settings,".cua-backups");
        Folder(backups);
        string lockId;
        using(var hash=SHA256.Create()) lockId=BitConverter.ToString(hash.ComputeHash(Utf8.GetBytes(config.ToUpperInvariant())));
        bool owns;
        using(var guard=new Mutex(true,@"Local\AntigravityComputerUse-"+lockId,out owns))
        {
            Require(owns,"Another installer is editing this configuration.");
            try {
            if(File.Exists(config)) Require((File.GetAttributes(config)&FileAttributes.ReparsePoint)==0,"Linked MCP configuration.");
            var before=Read(config);
            var next=Plan(args[0],before);
            if(Directory.Exists(parent)) Folder(parent);
            bool exists=Directory.Exists(folder);
            if(exists) { Folder(folder); Require(Same(Read(marker),owner),"Refusing a skill from another installation."); }
            if(File.Exists(skill)) Require((File.GetAttributes(skill)&FileAttributes.ReparsePoint)==0,"Linked skill.");
            var old=Read(skill);
            bool previous=old!=null && !Same(old,source);
            Require(!previous || (exists && PreviousSkill(old)),"Installed skill contains local edits.");
            string temp=Path.Combine(backups,Guid.NewGuid().ToString("N")+".tmp");
            string staged=temp+".skill", saved=temp+".previous";
            bool replaced=false;
            bool madeMarker=false, madeSkill=false, committed=false;
            try
            {
                if(next!=null)
                {
                    if(before!=null)
                    {
                        var ignore=Path.Combine(backups,".gitignore");
                        if(!File.Exists(ignore)) NewFile(ignore,Utf8.GetBytes("*\n"));
                        var backup=Path.Combine(backups,"mcp-"+Guid.NewGuid().ToString("N")+".json");
                        NewFile(backup,before);
                        Console.WriteLine("Backup saved at "+backup);
                    }
                    NewFile(temp,next);
                }
                if(install)
                {
                    Folder(parent); Folder(folder);
                    if(!exists) { NewFile(marker,owner); madeMarker=true; }
                    if(old==null) { NewFile(skill,source); madeSkill=true; }
                    else if(previous)
                    {
                        NewFile(staged,source);
                        Require(Same(Read(skill),old),"Skill changed. Please retry.");
                        File.Replace(staged,skill,saved);
                        replaced=true;
                        Require(Same(Read(saved),old),"Concurrent skill edit. Please retry.");
                        Console.WriteLine("Previous skill backed up at "+saved);
                    }
                }
                if(next!=null)
                {
                    Require(Same(Read(config),before),"MCP configuration changed. Please retry.");
                    if(before==null) File.Move(temp,config);
                    else File.Replace(temp,config,null);
                }
                committed=true;
                if(!install && exists)
                {
                    if(old!=null) File.Delete(skill);
                    File.Delete(marker);
                    if(!Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
                }
            }
            finally
            {
                if(!committed && replaced && Same(Read(skill),source)) File.Replace(saved,skill,null);
                if(File.Exists(staged)) File.Delete(staged);
                if(!committed && madeSkill) File.Delete(skill);
                if(!committed && madeMarker) File.Delete(marker);
                if(!committed && !exists && Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
                if(File.Exists(temp)) File.Delete(temp);
            }
            } finally { guard.ReleaseMutex(); }
        }
        Console.WriteLine(args[0]+" complete. Fully exit and reopen Antigravity. "+config);
    }
    static int Main(string[] args)
    {
        try
        {
            if (args.Length > 0 && args[0] == "install" &&
                PackageIntegrity.CurrentLevel() < PackageIntegrity.Medium)
            {
                Console.Error.WriteLine(
                    "CUA registration cannot continue: cua-register.exe is running at Low Integrity or below. " +
                    "The executable may have inherited a Low Mandatory Label from its parent folder. " +
                    "Use a verified package in a normal user folder or repair its executable labels from a trusted Medium Integrity process. " +
                    "No elevation is required.");
                return LowIntegrityExitCode;
            }
            Register(args);
            return 0;
        }
        catch(Exception e) { Console.Error.WriteLine(e.Message); return 1; }
    }
}
