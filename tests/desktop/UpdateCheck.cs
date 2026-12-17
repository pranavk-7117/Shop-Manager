using System;
using System.IO;
using System.Linq;
using GarmentManager;
class UpdateCheck {
    static void Reject(Action test){
        try{test();}catch(InvalidDataException){return;}
        throw new Exception("Unsafe release accepted.");
    }
    static void Main(string[] args){
        string arch=Environment.Is64BitProcess?"x64":"x86";
        string root=Directory.CreateDirectory(Path.Combine(".task-temp","update-"+Guid.NewGuid().ToString("N"))).FullName;
        var sig=File.ReadAllBytes("artifacts/latest-"+arch+".sig");
        var release=UpdateRelease.Verify(sig,arch);
        var bytes=File.ReadAllBytes("artifacts/GarmentManager-Windows7-"+arch+"-v"+release.Version+".zip");
        Reject(()=>UpdateRelease.Verify(sig,arch=="x64"?"x86":"x64"));
        var bad=(byte[])sig.Clone();bad[0]=(byte)(bad[0]=='A'?'B':'A');
        Reject(()=>UpdateRelease.Verify(bad,arch));
        bytes[0]^=1;
        Reject(()=>release.Install(root,bytes));
        bytes[0]^=1;
        foreach(var f in UpdateRelease.Files) File.Copy(Path.Combine(args[0],f),Path.Combine(root,f));
        var old=UpdateRelease.Installed(root,arch);
        string sentinel=Path.Combine(root,"shop-data.txt");
        File.WriteAllText(sentinel,"keep");
        using(var held=File.Open(Path.Combine(root,UpdateRelease.Files[1]),FileMode.Open,FileAccess.Read,FileShare.Read)){
            bool blocked=false;
            try{release.Install(root,bytes);}catch(IOException){blocked=true;}
            if(!blocked || UpdateRelease.Installed(root,arch)!=old) throw new Exception("Failed rollback");
        }
        foreach(var f in UpdateRelease.Files)
            if(!File.ReadAllBytes(Path.Combine(root,f)).SequenceEqual(File.ReadAllBytes(Path.Combine(args[0],f))))throw new Exception("Rollback mismatch");
        release.Install(root,bytes);
        if(UpdateRelease.Installed(root,arch)!=release.Version || File.ReadAllText(sentinel)!="keep") throw new Exception("Update failed");
        Reject(()=>release.Install(root,bytes));
        Console.WriteLine("PASS "+arch+" signed upgrade "+old+" -> "+release.Version+", wrong platform, signature tampering, hash, locked file rollback, repeat blocked");
    }
}
