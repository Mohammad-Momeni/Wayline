namespace Wayline;
// Used on the UI thread. Tokens also guard callbacks already in the dispatcher.
internal sealed class ConnectionIntent {
 long next;
 readonly Dictionary<string,(long token,bool wanted)> profiles=[];
 public bool ManuallyStopped {get;private set;}
 public long Begin(string id){long token=++next;profiles[id]=(token,true);return token;}
 public void Stop(string id){ManuallyStopped=true;profiles[id]=(++next,false);}
 public bool Allowed(string id,long token)=>profiles.TryGetValue(id,out var state)&&state.wanted&&state.token==token;
}
