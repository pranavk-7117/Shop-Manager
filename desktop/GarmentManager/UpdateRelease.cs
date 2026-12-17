using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace GarmentManager
{
    internal class UpdateRelease
    {
        internal string Version, Architecture, Notes, Digest;
        internal static readonly string[] Files={"GarmentManager.exe","System.Data.SQLite.dll","e_sqlite3.dll","release-manifest.txt"};
        internal static long Rank(string version)
        {
            var parts=Regex.Match(version,@"\A([0-9]{8})r([1-9][0-9]{0,5})\z");
            if(!parts.Success) throw new InvalidDataException("Unsupported release number.");
            return long.Parse(parts.Groups[1].Value)*1000000+int.Parse(parts.Groups[2].Value);
        }

        internal static string Installed(string folder,string arch)
        {
            string[] lines=File.ReadAllLines(Path.Combine(folder,Files[3]));
            if(lines.Length!=2 || !lines[0].StartsWith("Version=") || lines[1]!="Architecture="+arch)
                throw new InvalidDataException("Check the installed version and architecture.");
            string version=lines[0].Substring(8);
            Rank(version);
            return version;
        }

        internal static UpdateRelease Verify(byte[] envelope,string arch)
        {
            if(envelope.Length>32768) throw new InvalidDataException("Update notice too large.");
            string[] pair=Encoding.ASCII.GetString(envelope).Trim().Split('.');
            if(pair.Length!=2)throw new InvalidDataException("Invalid update notice.");
            byte[] payload=Convert.FromBase64String(pair[0]);
            using(var rsa=new RSACryptoServiceProvider(new CspParameters(24)))
            using(var key=new StreamReader(typeof(UpdateRelease).Assembly.GetManifestResourceStream("Publisher.xml"))){
                rsa.PersistKeyInCsp=false;
                rsa.FromXmlString(key.ReadToEnd());
                if(!rsa.VerifyData(payload,"SHA256",Convert.FromBase64String(pair[1])))
                    throw new InvalidDataException("Update signature invalid. Installation blocked.");
            }
            var fields=Encoding.UTF8.GetString(payload).Split(new[]{'\n'},4);
            if(fields.Length!=4 || fields[1]!=arch || !Regex.IsMatch(fields[2],@"\A[0-9A-F]{64}\z"))
                throw new InvalidDataException("Wrong platform or invalid package details.");
            Rank(fields[0]);
            return new UpdateRelease{Version=fields[0],Architecture=arch,Digest=fields[2],Notes=fields[3]};
        }

        internal void CheckBytes(byte[] bytes)
        {
            using(var sha=SHA256.Create())
                if(BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","")!=Digest)
                    throw new InvalidDataException("Download damaged or changed. Installation blocked.");
        }

        internal void Install(string folder,byte[] bytes)
        {
            CheckBytes(bytes);
            if(Rank(Version)<=Rank(Installed(folder,Architecture)))throw new InvalidDataException("Update is no longer newer.");
            string id=Guid.NewGuid().ToString("N");
            string stage=Path.Combine(folder,".stage-"+id);
            string rollback=Path.Combine(folder,"rollback-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+id.Substring(0,6));
            Directory.CreateDirectory(stage);
            try{
                using(var zip=new ZipArchive(new MemoryStream(bytes),ZipArchiveMode.Read)){
                    foreach(string name in Files){
                        var entry=zip.GetEntry(name);
                        if(entry==null || entry.Length<1 || entry.Length>67108864)throw new InvalidDataException("Incomplete package.");
                        using(var source=entry.Open())
                        using(var dest=new FileStream(Path.Combine(stage,name),FileMode.CreateNew))source.CopyTo(dest);
                    }
                }
                if(Installed(stage,Architecture)!=Version)throw new InvalidDataException("Release version mismatch.");
                using(var reader=new BinaryReader(File.OpenRead(Path.Combine(stage,Files[0])))){
                    reader.BaseStream.Position=60;
                    reader.BaseStream.Position=reader.ReadInt32();
                    if(reader.ReadInt32()!=0x4550 || reader.ReadUInt16()!=(Architecture=="x64"?0x8664:0x14c))
                        throw new InvalidDataException("Incorrect executable platform.");
                }
                Directory.CreateDirectory(rollback);
                foreach(string name in Files)File.Copy(Path.Combine(folder,name),Path.Combine(rollback,name));
                int changed=0;
                try{
                    foreach(string name in Files){
                        File.Replace(Path.Combine(stage,name),Path.Combine(folder,name),null);
                        changed++;
                    }
                }catch{
                    for(int i=changed-1;i>=0;i--)File.Copy(Path.Combine(rollback,Files[i]),Path.Combine(folder,Files[i]),true);
                    throw;
                }
            }finally{
                foreach(string name in Files)File.Delete(Path.Combine(stage,name));
                Directory.Delete(stage);
            }
        }
    }
}
