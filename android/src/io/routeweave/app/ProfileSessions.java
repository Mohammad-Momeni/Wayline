package io.routeweave.app;
import java.util.HashMap;
/** Admission is atomic: at most one device VPN, independent local proxies. */
final class ProfileSessions {
 private final HashMap<String,Boolean> modes=new HashMap<>();
 synchronized boolean add(String id,boolean vpn){if(modes.containsKey(id)||vpn&&modes.containsValue(true))return false;modes.put(id,vpn);return true;}
 synchronized void remove(String id){modes.remove(id);}
 synchronized int size(){return modes.size();}
}
