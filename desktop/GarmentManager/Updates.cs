using System;
using System.IO;
using System.Net;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using GarmentManager.Data;
using GarmentManager.Security;

namespace GarmentManager
{
    public partial class MainWindow
    {
        private static readonly string UpdateRoot=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GarmentManager","Updates");
        private static readonly string FeedFile=Path.Combine(UpdateRoot,"server.txt");
        private static readonly string Reminder=Path.Combine(UpdateRoot,"later.txt");
        private static readonly string UpdateArch=Environment.Is64BitProcess?"x64":"x86";
        private string _feed, _installed;
        private UpdateRelease _offer;
        private byte[] _notice;
        private int _checkId;

        private static string Server(string value)
        {
            Uri uri;
            if(!Uri.TryCreate(value.Trim(),UriKind.Absolute,out uri) || uri.Scheme!="https" || uri.UserInfo!="" || uri.Query!="" || uri.Fragment!="")
                throw new ArgumentException("Enter an HTTPS folder address without credentials.");
            return uri.AbsoluteUri.TrimEnd('/')+"/";
        }

        private static byte[] Fetch(string url,int max)
        {
            var request=(HttpWebRequest)WebRequest.Create(url);
            request.AllowAutoRedirect=false;
            request.Timeout=request.ReadWriteTimeout=30000;
            request.CachePolicy=new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
            using(var response=(HttpWebResponse)request.GetResponse())
            using(var source=response.GetResponseStream())
            using(var dest=new MemoryStream()){
                if(response.StatusCode!=HttpStatusCode.OK || response.ContentLength>max)throw new IOException("Unexpected update response.");
                var buffer=new byte[32768];
                int n;
                while((n=source.Read(buffer,0,buffer.Length))!=0){
                    if(dest.Length+n>max)throw new IOException("Update exceeds size limit.");
                    dest.Write(buffer,0,n);
                }
                return dest.ToArray();
            }
        }

        private void ClearOffer()
        {
            _offer=null; _notice=null;
            InstallUpdate.Visibility=LaterUpdate.Visibility=Visibility.Collapsed;
        }

        private void StartUpdateChecks()
        {
            _checkId++;
            ClearOffer();
            try{
                _installed=UpdateRelease.Installed(AppDomain.CurrentDomain.BaseDirectory,UpdateArch);
                UpdateStatus.Text="Installed "+_installed+" • "+UpdateArch;
                UpdateHost.Text=File.Exists(FeedFile)?File.ReadAllText(FeedFile):"";
                if(UpdateHost.Text==""){UpdateStatus.Text+=" • Set up your update server once.";return;}
                if(!File.Exists(Reminder) || File.GetLastWriteTimeUtc(Reminder).AddDays(1)<=DateTime.UtcNow)CheckRelease();
            }catch(Exception ex){UpdateStatus.Text=ex.Message;}
        }

        private void SaveUpdateHost_Click(object sender,RoutedEventArgs e)
        {
            try{
                RequireAdminForInventory();
                var host=Server(UpdateHost.Text);
                Directory.CreateDirectory(UpdateRoot);
                File.WriteAllText(FeedFile,host);
                CheckRelease();
            }catch(Exception ex){UpdateStatus.Text=ex.Message;}
        }
        private void CheckUpdate_Click(object sender,RoutedEventArgs e){CheckRelease();}
        private void LaterUpdate_Click(object sender,RoutedEventArgs e)
        {
            try{
                Directory.CreateDirectory(UpdateRoot);
                File.WriteAllText(Reminder,DateTime.UtcNow.ToString("o"));
                ClearOffer();
                UpdatePane.IsExpanded=false;
                UpdatePane.Header="Software updates";
                UpdateStatus.Text="Checking again at an admin sign-in after 24 hours.";
            }catch(Exception ex){UpdateStatus.Text=ex.Message;}
        }

        private async void CheckRelease()
        {
            int id=++_checkId;
            ClearOffer();
            try{
                RequireAdminForInventory();
                var session=_currentSession;
                var host=Server(UpdateHost.Text);
                string current=UpdateRelease.Installed(AppDomain.CurrentDomain.BaseDirectory,UpdateArch);
                UpdateStatus.Text="Checking for updates…";
                var bytes=await Task.Run(()=>Fetch(host+"latest-"+UpdateArch+".sig",32768));
                if(id!=_checkId || session!=_currentSession)return;
                var offer=UpdateRelease.Verify(bytes,UpdateArch);
                if(UpdateRelease.Rank(offer.Version)<=UpdateRelease.Rank(current)){
                    UpdateStatus.Text=current+" • Up to date.";return;
                }
                _feed=host;_offer=offer;_notice=bytes;
                UpdateStatus.Text=current+" → "+offer.Version+"\n"+offer.Notes;
                UpdatePane.Header="Update available";
                UpdatePane.IsExpanded=true;
                InstallUpdate.Visibility=LaterUpdate.Visibility=Visibility.Visible;
            }catch(Exception ex){if(id==_checkId)UpdateStatus.Text="Update check unavailable. "+ex.Message;}
        }

        private async void InstallUpdate_Click(object sender,RoutedEventArgs e)
        {
            bool exiting=false;
            try{
                RequireAdminForInventory();
                if(_offer==null)return;
                string helper=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"GMUpdate.exe");
                if(!File.Exists(helper))throw new IOException("Use the USB installer once to install the updater.");
                if(_cloudSyncInProgress || _cartRows.Count>0 || HasPieces() || QuickName.Text.Trim()!="" || _invoice.Count>0)
                    throw new InvalidOperationException("Finish billing, stock drafts and sync before updating.");
                if(MessageBox.Show(this,"Save any unfinished work first. Download "+_offer.Version+", back up this shop and restart? Windows may ask for administrator approval.",
                    "Update Garment Manager",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
                IsEnabled=false;
                _cloudSyncTimer.Stop();
                var release=_offer;
                string url=_feed+"GarmentManager-Windows7-"+UpdateArch+"-v"+release.Version+".zip";
                UpdateStatus.Text="Downloading and checking the new release…";
                byte[] bytes=await Task.Run(()=>Fetch(url,67108864));
                release.CheckBytes(bytes);
                RequireAdminForInventory();
                var dir=Directory.CreateDirectory(Path.Combine(UpdateRoot,Guid.NewGuid().ToString("N"))).FullName;
                File.WriteAllBytes(Path.Combine(dir,"release.zip"),bytes);
                File.WriteAllBytes(Path.Combine(dir,"release.sig"),_notice);
                string backup=Path.Combine(DatabaseBackupService.DefaultBackupDirectory,"before-"+release.Version+"-"+DateTime.Now.ToString("yyyyMMdd-HHmmssfff")+".sqlite");
                UpdateStatus.Text="Creating and checking database backup…";
                await Task.Run(()=>_databaseBackupService.CreateBackup(_databasePath,backup));
                AppLogger.Write("Verified pre-update backup: "+backup,null);
                Process.Start(new ProcessStartInfo(helper,Process.GetCurrentProcess().Id+" \""+dir+"\" "+release.Version){UseShellExecute=false,WorkingDirectory=AppDomain.CurrentDomain.BaseDirectory});
                exiting=true;
                Application.Current.Shutdown();
            }catch(Exception ex){UpdateStatus.Text="Update stopped. "+ex.Message;}
            finally{if(!exiting){IsEnabled=true;_cloudSyncTimer.Start();}}
        }
    }
}
