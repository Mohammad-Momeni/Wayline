package io.routeweave.app;
import java.util.*;
/** A queued request may be consumed once; Stop invalidates every older callback. */
final class ConnectionIntent {
 static final ConnectionIntent shared=new ConnectionIntent();
 private long next;
 private static final class State {final long token;final boolean wanted;boolean consumed;State(long token,boolean wanted){this.token=token;this.wanted=wanted;}}
 private final Map<String,State> profiles=new HashMap<>();
 synchronized long begin(String id){State s=new State(++next,true);profiles.put(id,s);return s.token;}
 synchronized long stop(String id){State s=new State(++next,false);profiles.put(id,s);return s.token;}
 synchronized long version(){return next;}
 synchronized boolean pending(String id){State s=profiles.get(id);return s!=null&&s.wanted&&!s.consumed;}
 synchronized void stopThrough(String id,long cutoff){for(String key:new ArrayList<>(profiles.keySet())){State s=profiles.get(key);if((id==null||id.equals(key))&&s.token<=cutoff)profiles.put(key,new State(++next,false));}}
 synchronized long current(String id){State s=profiles.get(id);return s==null?0:s.token;}
 synchronized boolean allowed(String id,long token){State s=profiles.get(id);return s!=null&&s.wanted&&s.token==token;}
 synchronized boolean consume(String id,long token){State s=profiles.get(id);if(!allowed(id,token)||s.consumed)return false;s.consumed=true;return true;}
}
