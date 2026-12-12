using System.IO;
using System.Text;
using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace Wayline;

public sealed partial class MainWindow
{
    bool libraryImporting;
    void DuplicateCombination()
    {
        if(current==null || engine!=null)return;
        SaveCurrent();
        var original=current;
        var copy=JsonSerializer.Deserialize<Profile>(JsonSerializer.Serialize(original,Store.Options),Store.Options)!;
        copy.Id=Guid.NewGuid().ToString("N");copy.Name=original.Name+" copy";
        foreach(var saved in copy.Xrays)
        {
            string file=Path.Combine(Store.DirectoryPath,"xray-"+Guid.NewGuid().ToString("N")+".json");
            File.Copy(saved.Exit.ConfigFile,file);saved.Exit=saved.Exit with {ConfigFile=file};saved.OwnedFile=true;
        }
        if(copy.RememberPassword && password.Password.Length>0)Vault.Set(copy.Id,password.Password);
        foreach(var pair in original.Before.Concat(original.After).Zip(copy.Before.Concat(copy.After)))
        {
            pair.Second.Id=Guid.NewGuid().ToString("N");pair.Second.Password=pair.First.Password;
            if(pair.Second.RememberPassword && pair.Second.Password.Length>0)Vault.Set(pair.Second.Id,pair.Second.Password);
        }
        data.Add(copy);Store.Save(data);profiles.Items.Refresh();profiles.SelectedItem=copy;
    }
    async Task ImportLibraryDialog()
    {
        if(current==null)return;
        var dialog=new XrayTextDialog(""){Owner=this,Title="Import subscription or node list"};
        if(dialog.ShowDialog()==true)await ImportLibrary(current,dialog.Value);
    }
    async Task RefreshSubscriptions()
    {
        if(current==null)return;
        if(current.Subscriptions.Count==0){MessageBox.Show(this,"Add a subscription URL first.");return;}
        var target=current;
        foreach(var subscription in target.Subscriptions.Where(s=>selectedSubscription=="*" || s.Id==selectedSubscription).ToArray())await ImportLibrary(target,subscription.Url);
    }
    async Task ImportLibrary(Profile target,string text)
    {
        if(libraryImporting)return;
        libraryImporting=true;SetSessionLock(engine!=null);
        try
        {
            string value=text.Trim();bool remote=value.StartsWith("https://",StringComparison.OrdinalIgnoreCase);
            var start=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"engine","wayline-engine.exe"),"--import-library")
            {UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8,StandardInputEncoding=new UTF8Encoding(false)};
            using var child=Process.Start(start)??throw new InvalidOperationException("Cannot start subscription importer.");
            var output=child.StandardOutput.ReadToEndAsync();var errors=child.StandardError.ReadToEndAsync();
            await child.StandardInput.WriteAsync(JsonSerializer.Serialize(new {text=remote?"":value,url=remote?value:"",proxy=engine!=null && directDownload.IsChecked!=true?$"socks5://127.0.0.1:{(sessions.TryGetValue(target.Id,out var session)?session.Port:target.ListenPort)}":""}));child.StandardInput.Close();
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(35));
            try{await child.WaitForExitAsync(deadline.Token);}catch{child.Kill(true);throw new InvalidOperationException("Subscription import timed out.");}
            string result=await output;string error=await errors;
            if(child.ExitCode!=0)throw new InvalidOperationException(error.Trim());
            if(!data.Contains(target))throw new InvalidOperationException("The target profile was removed.");
            using var document=JsonDocument.Parse(result);
            var subscription=remote?target.Subscriptions.FirstOrDefault(s=>s.Url==value):null;
            if(remote && subscription==null){subscription=new XraySubscription{Url=value,Name=Uri.UnescapeDataString(new Uri(value).Fragment.TrimStart('#'))};if(subscription.Name.Length==0)subscription.Name="Subscription";}
            int added=0,updated=0;
            var indexed=target.Xrays.Where(n=>n.RemoteKey.Length>0).GroupBy(n=>n.SubscriptionId+"|"+n.RemoteKey).ToDictionary(g=>g.Key,g=>g.First(),StringComparer.Ordinal);
            foreach(var node in document.RootElement.GetProperty("nodes").EnumerateArray())
            {
                string key=node.GetProperty("key").GetString()!;
                indexed.TryGetValue((subscription?.Id??"")+"|"+key,out var saved);
                if(saved!=null){saved.Name=ImportText.LooksGarbled(saved.Name)?node.GetProperty("name").GetString()!:saved.Name;updated++;continue;}
                string file=Path.Combine(Store.DirectoryPath,"xray-"+Guid.NewGuid().ToString("N")+".json");Directory.CreateDirectory(Store.DirectoryPath);await File.WriteAllTextAsync(file,node.GetProperty("config").GetRawText());
                string executable=Path.Combine(AppContext.BaseDirectory,"engine","xray.exe");
                target.Xrays.Add(new SavedXray{Name=node.GetProperty("name").GetString()!,Exit=new XrayExit(executable,file,""),OwnedFile=true,SubscriptionId=subscription?.Id??"",RemoteKey=key});added++;
            }
            if(subscription!=null){subscription.UpdatedAt=DateTime.UtcNow;if(!target.Subscriptions.Contains(subscription))target.Subscriptions.Add(subscription);}
            if(subscription!=null)selectedSubscription=subscription.Id;
            Store.Save(data);if(current==target)RefreshChains();
            if(document.RootElement.TryGetProperty("warnings",out var warnings))foreach(var warning in warnings.EnumerateArray())Log(warning.GetString()??"");
            Log($"Library: {added} added, {updated} unchanged, {document.RootElement.GetProperty("skipped").GetInt32()} unsupported entries skipped. Add chosen nodes as hops. Existing chain references were preserved.");
        }
        catch(Exception e){MessageBox.Show(this,e.Message,"Subscription import");}
        finally{libraryImporting=false;SetSessionLock(engine!=null);}
    }
}
