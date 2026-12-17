using System;
using System.IO;
using System.Diagnostics;
using System.Windows.Forms;

namespace GarmentManager
{
    class UpdateRunner
    {
        [STAThread]
        static int Main(string[] args)
        {
            string home=AppDomain.CurrentDomain.BaseDirectory;
            string arch=Environment.Is64BitProcess?"x64":"x86";
            bool restart=false;
            try{
                if(args.Length!=3) throw new ArgumentException("Start the update in Garment Manager.");
                string notice=Path.Combine(args[1],"release.sig");
                string package=Path.Combine(args[1],"release.zip");
                if(args[0]=="apply"){
                    if(new FileInfo(notice).Length>32768 || new FileInfo(package).Length>67108864)throw new InvalidDataException("Package too large.");
                    var release=UpdateRelease.Verify(File.ReadAllBytes(notice),arch);
                    if(release.Version!=args[2])throw new InvalidDataException("Release changed.");
                    release.Install(home,File.ReadAllBytes(package));
                    return 0;
                }
                int pid=int.Parse(args[0]);
                try{
                    using(var app=Process.GetProcessById(pid))
                        if(!app.WaitForExit(30000))throw new IOException("Garment Manager is still open.");
                }catch(ArgumentException){}
                restart=true;
                using(var child=Process.Start(new ProcessStartInfo(Path.Combine(home,"GMUpdate.exe"),
                    "apply \""+args[1]+"\" "+args[2]){UseShellExecute=true,Verb="runas",WorkingDirectory=home})){
                    child.WaitForExit();
                    if(child.ExitCode!=0)return 1;
                }
                return 0;
            }catch(Exception ex){
                MessageBox.Show("Update stopped. "+ex.Message+"\nIf needed use the rollback folder and matching pre-update backup.","Garment Manager");
                return 1;
            }finally{
                if(restart){
                    try{Process.Start(new ProcessStartInfo(Path.Combine(home,"GarmentManager.exe")){WorkingDirectory=home,UseShellExecute=false});}
                    catch(Exception ex){MessageBox.Show("Restart failed. "+ex.Message);}
                }
            }
        }
    }
}
