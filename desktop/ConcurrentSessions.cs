using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
namespace Wayline;
public sealed partial class MainWindow {
 void ShowActiveSessions(){var window=new Window{Title="Active connections",Owner=this,Width=580,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner};var panel=new StackPanel{Margin=new Thickness(18)};window.Content=panel;foreach(var session in sessions.Values.ToArray()){var row=new StackPanel{Orientation=Orientation.Horizontal};row.Children.Add(new TextBlock{Text=$"{session.Profile.Name} | {session.Profile.Mode} | 127.0.0.1:{session.PublicPort}",Margin=new Thickness(8)});var stop=new Button{Content="Disconnect",Padding=new Thickness(8)};stop.Click+=async(_,_)=>{await StopSession(session);window.Close();};row.Children.Add(stop);panel.Children.Add(row);}window.ShowDialog();}
 static async Task StopProcess(Process process){
  try {
   if(process.HasExited)return;
   var exit=process.WaitForExitAsync();
   try{using var timeout=new CancellationTokenSource(1000);await process.StandardInput.WriteLineAsync("{\"command\":\"disconnect\"}".AsMemory(),timeout.Token);await process.StandardInput.FlushAsync(timeout.Token);}catch(Exception e)when(e is System.IO.IOException or InvalidOperationException or OperationCanceledException){}
   // Close the pipe itself even if a configuration write is still in flight.
   try{process.StandardInput.BaseStream.Close();}catch(Exception e)when(e is System.IO.IOException or InvalidOperationException){}
   if(await Task.WhenAny(exit,Task.Delay(20000))!=exit&&!process.HasExited)process.Kill(true);
   await exit;
  }catch(InvalidOperationException){}
 }

 async Task StopSession(RunningSession session){if(queuedRouting?.Id==session.Profile.Id){routingDebounce.Stop();queuedRouting=null;}connectionIntent.Stop(session.Profile.Id);session.CertificateRetry=false;if(current?.Id==session.Profile.Id)SetStatus("DISCONNECTING");await StopProcess(session.Process);}
 async Task StopAllSessions(){await Task.WhenAll(sessions.Values.ToArray().Select(StopSession));}
}
