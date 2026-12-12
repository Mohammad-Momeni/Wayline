package io.routeweave.app;

import android.app.*;
import android.content.Intent;
import android.content.pm.ServiceInfo;
import android.net.*;
import android.os.*;
import android.system.*;
import java.io.*;
import java.net.*;
import java.nio.charset.StandardCharsets;
import java.util.*;
import java.util.concurrent.*;
import java.util.concurrent.atomic.AtomicBoolean;
import java.text.SimpleDateFormat;
import org.json.*;

public final class TunnelService extends VpnService {
    static final String EVENT="io.routeweave.app.EVENT", STOP="io.routeweave.app.STOP";
    static volatile boolean monitorEnabled=true;
    static final Map<String,String> trafficSnapshots=new java.util.concurrent.ConcurrentHashMap<>();
    @Override public void onCreate(){super.onCreate();monitorEnabled=getSharedPreferences("appearance",0).getBoolean("monitorTraffic",true);}
    static volatile boolean running;
    static volatile String vpnProfile;
    private JSONObject replacement;
    private final Map<String,JSONObject> routingReplacements=new HashMap<>();
    private int queuedStarts;
    private void queueSession(JSONObject next){queuedStarts++;main.post(()->{queuedStarts--;onStartCommand(new Intent(this,TunnelService.class).putExtra("config",next.toString()),0,0);});}
    static volatile String lastStatus="Disconnected", certificate="";
    static final Map<String,String> certificates=new java.util.concurrent.ConcurrentHashMap<>();
    static final ArrayList<String> history=new ArrayList<>();
    private final Handler main=new Handler(Looper.getMainLooper());
    private volatile Session active;
    private final ProfileSessions admission=new ProfileSessions();
    private final Map<String,Session> sessions=new java.util.concurrent.ConcurrentHashMap<>();
    static final Map<String,String> statuses=new java.util.concurrent.ConcurrentHashMap<>();
    static final Map<String,Integer> ports=new java.util.concurrent.ConcurrentHashMap<>();
    static final Map<String,Integer> proxyPorts=new java.util.concurrent.ConcurrentHashMap<>();
    static boolean connected(String id){return statuses.containsKey(id);}

    @Override public synchronized int onStartCommand(Intent intent,int flags,int startId) {
        if(intent!=null && STOP.equals(intent.getAction())) {
            String target=intent.getStringExtra("profileId");long cutoff=intent.getLongExtra("requestToken",0);if(cutoff==0){cutoff=intent.getLongExtra("requestCutoff",ConnectionIntent.shared.version());ConnectionIntent.shared.stopThrough(target,cutoff);}for(Session session:sessions.values())if((target==null||target.equals(session.id))&&session.requestToken<=cutoff)session.cancel();if(sessions.isEmpty())stopSelf();
            return START_NOT_STICKY;
        }
        if(intent!=null&&intent.hasExtra("routingUpdate")){try{JSONObject update=new JSONObject(intent.getStringExtra("routingUpdate"));Session previous=sessions.get(update.getString("profileId"));if(previous==null||!previous.wanted())return START_NOT_STICKY;JSONObject next=new JSONObject(previous.config.toString());for(String key:new String[]{"domainPolicy","afterDomainPolicy","directDns","appFilterMode","appFilterApps","afterFilterMode","afterFilterApps"})if(update.has(key))next.put(key,update.get(key));for(String side:new String[]{"before","after"})if(update.has(side)){JSONArray old=next.optJSONArray(side),rules=update.getJSONArray(side);for(int i=0;i<rules.length();i++){JSONObject rule=rules.getJSONObject(i);if(rule.optString("password").isEmpty()&&old!=null)for(int j=0;j<old.length();j++){JSONObject prior=old.getJSONObject(j);if(!rule.optString("id").isEmpty()&&rule.optString("id").equals(prior.optString("id"))&&rule.optString("host").equals(prior.optString("host"))&&rule.optString("username").equals(prior.optString("username")))rule.put("password",prior.optString("password"));}}next.put(side,rules);}ConnectionIntent.shared.stop(previous.id);next.put("requestToken",ConnectionIntent.shared.begin(previous.id));routingReplacements.put(previous.id,next);previous.cancel();return START_NOT_STICKY;}catch(Exception error){event("error","Routing update failed: "+error.getMessage());return START_NOT_STICKY;}}
        String json=intent==null?null:intent.getStringExtra("config");

        if(json==null) { if(sessions.isEmpty())stopSelf(); return START_NOT_STICKY; }
        Session created=null;
        try {
            JSONObject requested=new JSONObject(json);if("vpn".equals(requested.optString("mode"))&&active!=null&&!active.id.equals(requested.optString("profileId"))&&requested.optBoolean("replaceVpn")&&ConnectionIntent.shared.allowed(requested.optString("profileId"),requested.optLong("requestToken"))){replacement=requested;ConnectionIntent.shared.stop(active.id);active.cancel();return START_NOT_STICKY;}Session session=new Session(requested);created=session;if(!ConnectionIntent.shared.consume(session.id,session.requestToken)){if(sessions.isEmpty()){vpnProfile=null;stopSelf();}return START_NOT_STICKY;}
            if(sessions.containsKey(session.id))return START_NOT_STICKY;
            if(!admission.add(session.id,"vpn".equals(session.config.optString("mode")))) {event("error","Another profile is using VPN mode. Disconnect it first.");return START_NOT_STICKY;}
            sessions.put(session.id,session);statuses.put(session.id,"Connecting");if("vpn".equals(session.config.optString("mode"))){active=session;vpnProfile=session.id;}
            running=true;
            certificate="";certificates.remove(session.id);
            foreground();
            new Thread(session,"Wayline-session").start();
        } catch(Exception error) {
            if(created!=null){sessions.remove(created.id);admission.remove(created.id);statuses.remove(created.id);if(active==created)active=null;}
            running=!sessions.isEmpty();if(!running)vpnProfile=null;
            event("error","Cannot start session: "+error.getMessage());
            if(!running)stopSelf();
        }
        return START_NOT_STICKY;
    }

    private void foreground() {
        NotificationManager manager=getSystemService(NotificationManager.class);
        manager.createNotificationChannel(new NotificationChannel("connection","VPN connection",NotificationManager.IMPORTANCE_LOW));
        PendingIntent open=PendingIntent.getActivity(this,1,new Intent(this,MainActivity.class),PendingIntent.FLAG_UPDATE_CURRENT|PendingIntent.FLAG_IMMUTABLE);
        PendingIntent stop=PendingIntent.getService(this,2,new Intent(this,TunnelService.class).setAction(STOP).putExtra("requestCutoff",ConnectionIntent.shared.version()),PendingIntent.FLAG_UPDATE_CURRENT|PendingIntent.FLAG_IMMUTABLE);
        Notification notification=new Notification.Builder(this,"connection").setContentTitle("Wayline")
            .setContentText(active==null?"Proxy sessions active":statuses.getOrDefault(active.id,"Setting up connection")).setSmallIcon(getResources().getIdentifier("wayline_notification","drawable",getPackageName()))
            .setContentIntent(open).setOngoing(true)
            .addAction(new Notification.Action.Builder(null,"Disconnect",stop).build()).build();
        if(Build.VERSION.SDK_INT>=34) startForeground(1,notification,ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE);
        else startForeground(1,notification);
    }

    private final class Session implements Runnable {
        final JSONObject config;
        final String id;final long requestToken;
        void event(String type,String text){TunnelService.this.eventFor(this,type,text);}
        final boolean reconnect;
        final AtomicBoolean cancelled=new AtomicBoolean();
        final Object networkLock=new Object();
        volatile long networkGeneration;
        final Runnable refreshNetwork=()->updateNetwork();
        final ArrayList<String> secrets=new ArrayList<>();
        volatile Attempt attempt;
        volatile Network network;
        ConnectivityManager.NetworkCallback callback;
        PowerManager.WakeLock power;

        Session(JSONObject config) {
            this.config=config;id=config.optString("profileId","legacy");requestToken=config.optLong("requestToken");
            reconnect=config.optBoolean("autoReconnect");
            secrets.add(config.optString("password"));
            for(String side:new String[]{"before","after"}) {
                JSONArray hops=config.optJSONArray(side);
                if(hops!=null) for(int i=0;i<hops.length();i++) secrets.add(hops.optJSONObject(i).optString("password"));
            }
        }
        boolean wanted(){return !cancelled.get()&&ConnectionIntent.shared.allowed(id,requestToken);}
        void cancel() {
            cancelled.set(true);
            synchronized(networkLock){networkLock.notifyAll();}
            Attempt current=attempt;
            if(current!=null) current.close();
        }
        void restart(Attempt expected,String reason) {
            if(!wanted() || attempt!=expected || expected.closed.get()) return;
            event("log",reason);
            expected.close();
        }
        void transportFailure(Attempt expected,String reason) {
            if(!wanted() || attempt!=expected || expected.closed.get()) return;
            if(!expected.transportFailed.compareAndSet(false,true)) return;
            event("log",reason+". Waiting for the engine's exit reason.");
            main.postDelayed(()->{
                if(!cancelled.get() && attempt==expected && !expected.closed.get()) restart(expected,"Packet bridge did not recover");
            },10000);
        }
        void scheduleNetworkRefresh() {
            // Coalesce handover callbacks; a second available network must not
            // tear down a healthy tunnel merely because it appeared last.
            main.removeCallbacks(refreshNetwork);
            main.postDelayed(refreshNetwork,750);
        }
        void updateNetwork() {
            if(!wanted())return;
            ConnectivityManager connectivity=getSystemService(ConnectivityManager.class);
            ArrayList<NetworkChoice.Candidate<Network>> candidates=new ArrayList<>();
            for(Network item:connectivity.getAllNetworks()) {
                NetworkCapabilities caps=connectivity.getNetworkCapabilities(item);
                LinkProperties link=connectivity.getLinkProperties(item);
                if(caps==null)continue;
                boolean ready=link!=null && !link.getLinkAddresses().isEmpty() && !link.getRoutes().isEmpty();
                if(Build.VERSION.SDK_INT>=28)ready&=caps.hasCapability(NetworkCapabilities.NET_CAPABILITY_NOT_SUSPENDED);
                candidates.add(new NetworkChoice.Candidate<>(item,caps.hasCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET),
                    caps.hasTransport(NetworkCapabilities.TRANSPORT_VPN),ready,caps.hasCapability(NetworkCapabilities.NET_CAPABILITY_VALIDATED),
                    caps.hasTransport(NetworkCapabilities.TRANSPORT_WIFI)));
            }
            Network previous=network;
            Network selected=NetworkChoice.choose(candidates,connectivity.getActiveNetwork(),previous);
            if(Objects.equals(previous,selected))return;
            synchronized(networkLock) {
                network=selected;
                networkGeneration++;
                networkLock.notifyAll();
            }
            Attempt current=attempt;
            if(reconnect && current!=null)
                restart(current,selected==null?"Underlying network unavailable":"Underlying network changed; reconnecting");
        }
        void watchNetwork() {
            ConnectivityManager connectivity=getSystemService(ConnectivityManager.class);
            callback=new ConnectivityManager.NetworkCallback() {
                @Override public void onAvailable(Network available) {scheduleNetworkRefresh();}
                @Override public void onLost(Network lost) {scheduleNetworkRefresh();}
                @Override public void onCapabilitiesChanged(Network item,NetworkCapabilities caps) {scheduleNetworkRefresh();}
                @Override public void onLinkPropertiesChanged(Network item,LinkProperties link) {scheduleNetworkRefresh();}
            };
            // A default callback follows the VPN itself once it is established,
            // hiding physical-network restoration on older Android releases.
            connectivity.registerNetworkCallback(new NetworkRequest.Builder()
                .addCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)
                .addCapability(NetworkCapabilities.NET_CAPABILITY_NOT_VPN).build(),callback);
            updateNetwork();
        }
        boolean awaitNetwork() throws InterruptedException {
            synchronized(networkLock) {
                if(network==null && !cancelled.get())event("status","Waiting for Wi-Fi or mobile network");
                long until=SystemClock.elapsedRealtime()+5000;
                while(network==null && wanted()) {
                    if(!reconnect && SystemClock.elapsedRealtime()>=until)return false;
                    networkLock.wait(1000);
                }
                return wanted();
            }
        }
        void awaitRetry(long seconds,long generation) throws InterruptedException {
            synchronized(networkLock) {
                long until=SystemClock.elapsedRealtime()+seconds*1000;
                while(wanted() && networkGeneration==generation) {
                    long remaining=until-SystemClock.elapsedRealtime();
                    if(remaining<=0)break;
                    networkLock.wait(remaining);
                }
            }
        }
        @Override public void run() {
            long delay=2;
            try {
                power=getSystemService(PowerManager.class).newWakeLock(PowerManager.PARTIAL_WAKE_LOCK,"Wayline:VPN");
                power.setReferenceCounted(false);
                power.acquire();
                watchNetwork();
                while(wanted()) {
                    if(!awaitNetwork())break;
                    long generation=networkGeneration;
                    long started=SystemClock.elapsedRealtime();
                    Attempt current=new Attempt(this);
                    attempt=current;
                    try { current.runEngine(); }
                    catch(Exception error) {
                        if(error instanceof SecurityException) current.retryable=false;
                        if(!cancelled.get() && !current.closed.get())
                            event("error","Connection failed: "+error.getMessage());
                    } finally {
                        current.close();
                        current.awaitExit();
                        attempt=null;
                    }
                    if(!wanted() || !reconnect || !current.retryable) break;
                    if(SystemClock.elapsedRealtime()-started>60000) delay=2;
                    event("status","Reconnecting in "+delay+" seconds");
                    awaitRetry(delay,generation);
                    delay=Math.min(delay*2,30);
                }
            } catch(Exception error) {
                if(!cancelled.get()) event("error","Session stopped: "+error.getMessage());
            } finally {
                cancel();
                main.removeCallbacks(refreshNetwork);
                if(callback!=null) try { getSystemService(ConnectivityManager.class).unregisterNetworkCallback(callback); } catch(Exception ignored) {}
                if(power!=null && power.isHeld()) power.release();
                main.post(()->finish(this));
            }
        }
    }

    private final class Attempt {
        final Session owner;
        final AppTraffic appTraffic=new AppTraffic(TunnelService.this);
        final AtomicBoolean closed=new AtomicBoolean();
        final AtomicBoolean transportFailed=new AtomicBoolean();
        final CountDownLatch engineStopped=new CountDownLatch(1);
        volatile boolean retryable=true;
        volatile java.lang.Process child;
        volatile OutputStreamWriter input;
        volatile ParcelFileDescriptor tunnel;
        volatile DatagramSocket socket;
        int exitUid=-1;
        final java.util.Set<String> bypassProviders=new java.util.HashSet<>();
        boolean hopRouting, domainRouting, unknownOwnerReported;
 HopPolicy mainAppPolicy=new HopPolicy("all",java.util.Collections.emptySet());
        HopPolicy profilePolicy=new HopPolicy("all",java.util.Collections.emptySet());
        final java.util.List<HopPolicy> hopPolicies=new java.util.ArrayList<>();
        boolean exitSeen;
        long lastTime,lastIn,lastOut;
        final LinkedHashMap<String,Integer> owners=new LinkedHashMap<String,Integer>(256,0.75f,true) {
            @Override protected boolean removeEldestEntry(Map.Entry<String,Integer> entry) { return size()>4096; }
        };

        Attempt(Session owner) { this.owner=owner; }
        void event(String type,String text){owner.event(type,text);}
        void configure(JSONObject config) throws Exception {
            config.remove("androidLocalExit");domainRouting=DomainRules.activeProfile(config);
 if(domainRouting){Set<Integer> identities=new HashSet<>();JSONArray packages=config.optJSONArray("appFilterApps");if(packages!=null)for(int i=0;i<packages.length();i++)try{identities.add(getPackageManager().getApplicationInfo(packages.getString(i),0).uid);}catch(android.content.pm.PackageManager.NameNotFoundException ignored){}mainAppPolicy=new HopPolicy(config.optString("appFilterMode","all"),identities);}
            if(!config.optBoolean("mainVpnEnabled",true) && "vpn".equals(config.optString("mode"))){
                for(String side:new String[]{"before","after"}){JSONArray chain=config.optJSONArray(side);if(chain!=null)for(int i=0;i<chain.length();i++){JSONObject hop=chain.getJSONObject(i);String host=hop.optString("host");if("localhost".equalsIgnoreCase(host)||host.startsWith("127.")){String provider=hop.optString("androidPackage");if(provider.isEmpty())throw new IOException("Choose the app providing the local proxy, or import its Xray configuration.");if(provider.equals(getPackageName()))throw new IOException("Select the external local proxy app.");getPackageManager().getApplicationInfo(provider,0);bypassProviders.add(provider);}}}
            }

            String profileMode=config.optString("afterFilterMode","all");Set<Integer> profileUids=new HashSet<>();JSONArray profilePackages=config.optJSONArray("afterFilterApps"),profileIdentities=new JSONArray();
            if(profilePackages!=null)for(int i=0;i<profilePackages.length();i++)try{int uid=getPackageManager().getApplicationInfo(profilePackages.getString(i),0).uid;profileUids.add(uid);profileIdentities.put("uid:"+uid);}catch(android.content.pm.PackageManager.NameNotFoundException gone){}
            config.put("afterFilterApps",profileIdentities);profilePolicy=new HopPolicy(profileMode,profileUids);hopRouting="vpn".equals(config.optString("mode")) && !"all".equals(profileMode);
            JSONArray after=config.optJSONArray("after");
            if(after==null || after.length()==0){hopRouting=domainRouting;return;}
            for(int i=0;i<after.length();i++) {
                JSONObject hop=after.getJSONObject(i);String policy=hop.optString("appFilterMode","all");
                java.util.Set<Integer> uids=new java.util.HashSet<>();JSONArray packages=hop.optJSONArray("appFilterApps"),identities=new JSONArray();
                if(packages!=null)for(int j=0;j<packages.length();j++) {
                    String name=packages.getString(j);
                    try {int uid=getPackageManager().getApplicationInfo(name,0).uid;uids.add(uid);identities.put("uid:"+uid);}
                    catch(android.content.pm.PackageManager.NameNotFoundException removed) {event("log","An app selected for a hop is no longer installed");}
                }
                hop.put("appFilterApps",identities);hopPolicies.add(new HopPolicy(policy,uids));
                if("vpn".equals(config.optString("mode")) && ("include".equals(policy)||"exclude".equals(policy)))hopRouting=true;
            }
            if(domainRouting)hopRouting=true;
 if(hopRouting && (!domainRouting||domainNeedsOwners()) && Build.VERSION.SDK_INT<29)try(BufferedReader probe=new BufferedReader(new FileReader("/proc/net/tcp"))) {probe.readLine();}
            catch(IOException denied) {throw new IOException("This Android version does not expose socket owners. Per-hop app rules cannot be applied safely on this device.");}
            if(!config.optBoolean("mainVpnEnabled",true))return;
            JSONObject first=after.getJSONObject(0);
            String host=first.optString("host");
            if(!"localhost".equalsIgnoreCase(host) && !host.matches("127\\.[0-9]+\\.[0-9]+\\.[0-9]+")) return;
            retryable=false;
            if(Build.VERSION.SDK_INT<29) throw new Exception("Local exit app routing requires Android 10+. Import its Xray configuration directly on this phone.");
            if(!"vpn".equals(config.optString("mode")) || !"socks5".equals(first.optString("type")))
                throw new Exception("Use a local SOCKS5 exit in VPN mode.");
            String packageName=first.optString("androidPackage");
            if(packageName.isEmpty()) throw new Exception("Choose the app providing the local After proxy.");
            exitUid=getPackageManager().getApplicationInfo(packageName,0).uid;
            if(exitUid==getApplicationInfo().uid) throw new Exception("Choose the external proxy app.");
            config.put("androidLocalExit",true);
            if(config.optBoolean("androidDnsAfter"))event("log","External local proxy: DNS stays on the raw VPN to avoid a resolver loop");
            config.put("androidDnsAfter",false);
            retryable=true;
        }
        void runEngine() throws Exception {
            JSONObject config=new JSONObject(owner.config.toString());
            config.put("autoReconnect",false);config.put("domainLeaseFile",new File(getFilesDir(),"domain-leases-v1.jsonl").getAbsolutePath());
            configure(config);
            Network physical=owner.network;
            if(physical!=null) {
                LinkProperties properties=getSystemService(ConnectivityManager.class).getLinkProperties(physical);
                if(properties!=null) {
                    JSONArray dns=new JSONArray();
                    for(InetAddress address:properties.getDnsServers()) dns.put(address.getHostAddress());
                    config.put("bootstrapDns",dns);
                }
            }
            File binary=new File(getApplicationInfo().nativeLibraryDir,"libwayline.so");
            if(!binary.isFile()) { retryable=false; throw new IOException("VPN engine missing for this CPU architecture."); }
            if(!owner.wanted()) return;
            event("status","Connecting");
            synchronized(this) {
                if(closed.get() || !owner.wanted()) return;
                child=new ProcessBuilder(binary.getAbsolutePath(),"--session").directory(getFilesDir()).start();
                input=new OutputStreamWriter(child.getOutputStream(),StandardCharsets.UTF_8);
                input.write(config.toString()+"\n");
                input.flush();
            }
            new Thread(()->{
                try(BufferedReader reader=new BufferedReader(new InputStreamReader(child.getErrorStream(),StandardCharsets.UTF_8))) {
                    String line;
                    while((line=reader.readLine())!=null && !closed.get()) event("log",line);
                } catch(IOException ignored) {}
            },"Wayline-diagnostics").start();
            try(BufferedReader reader=new BufferedReader(new InputStreamReader(child.getInputStream(),StandardCharsets.UTF_8))) {
                String line;
                while((line=reader.readLine())!=null && !closed.get()) {
                    JSONObject record=new JSONObject(line);
                    String type=record.optString("type");
                    if("listener".equals(type)){ports.put(owner.id,record.getInt("listenPort"));proxyPorts.put(owner.id,record.getInt("proxyPort"));event("log",record.getInt("proxyPort")>0?"SOCKS5 / HTTP: 127.0.0.1:"+record.getInt("proxyPort"):"Local proxy disabled");}
                    else if("tun".equals(type)) establish(record);
                    else if("certificate".equals(type)) {
                        retryable=false;
                        certificate=record.optString("sha256");certificates.put(owner.id,certificate);
                        event("certificate","Gateway certificate rejected. Verify SHA-256 before trusting: "+certificate);
                    } else if("readiness".equals(type))event("status",record.optString("message"));
                    else if("stats".equals(type)) statistics(record);
                    else {
                        if("error".equals(type)) retryable=record.optBoolean("retryable",false);
                        event(type,"Connected".equals(record.optString("message"))?"Tunnel ready · checking route":record.optString("message"));
                    }
                }
            }
            if(!closed.get()) event("log","Engine ended ("+child.waitFor()+")");
        }
        synchronized void establish(JSONObject record) throws Exception {
            if(closed.get() || !owner.wanted()) return;
            if(tunnel!=null || !"vpn".equals(owner.config.optString("mode"))) throw new IOException("Unexpected VPN interface request");
            int port=record.getInt("port");
            String token=record.getString("token");
            if(port<1 || port>65535 || token.isEmpty() || token.length()>128) throw new IOException("Invalid VPN packet channel");
            Builder builder=new Builder().setSession("Wayline").setMtu(record.optInt("mtu",1300))
                .addAddress(record.optString("address","10.77.0.2"),record.optInt("prefix",30))
                .addRoute("0.0.0.0",0).addDnsServer("198.18.0.1").setBlocking(false);
            if(domainRouting)builder.addAddress("fdfe:77::2",126).addRoute("::",0);
 applyAppFilter(builder);
            if(Build.VERSION.SDK_INT>=29) builder.setMetered(false);
            // Engine sockets follow Android's default physical routing (own UID is
            // excluded). Pinning only the advertised network leaves a stale VPN
            // capability after a mobile/Wi-Fi handover.
            builder.setUnderlyingNetworks(null);
            tunnel=builder.establish();
            if(tunnel==null) { retryable=false; throw new IOException("VPN permission was revoked. Reconnect and approve the request."); }
            socket=new DatagramSocket(new InetSocketAddress(InetAddress.getByName("127.0.0.1"),0));
            socket.setReceiveBufferSize(4<<20);
            socket.setSendBufferSize(4<<20);
            socket.connect(InetAddress.getByName("127.0.0.1"),port);
            byte[] authentication=token.getBytes(StandardCharsets.UTF_8);
            socket.send(new DatagramPacket(authentication,authentication.length));
            ParcelFileDescriptor descriptor=tunnel;
            DatagramSocket channel=socket;
            new Thread(()->pumpOut(descriptor,channel),"Wayline-tun-out").start();
            new Thread(()->pumpIn(descriptor,channel),"Wayline-tun-in").start();
            event("status","VPN interface ready");
        }
        void applyAppFilter(Builder builder)throws Exception {
            if(domainRouting){builder.addDisallowedApplication(getPackageName());for(String provider:bypassProviders)builder.addDisallowedApplication(provider);return;}
 String mode=owner.config.optString("appFilterMode","all");JSONArray apps=owner.config.optJSONArray("appFilterApps");
            java.util.LinkedHashSet<String> selected=new java.util.LinkedHashSet<>();if(apps!=null)for(int i=0;i<apps.length();i++)if(!getPackageName().equals(apps.getString(i)))selected.add(apps.getString(i));
            JSONArray after=owner.config.optJSONArray("after");String provider="";if(exitUid>=0&&after!=null&&after.length()>0)provider=after.getJSONObject(0).optString("androidPackage");
            retryable=false;
            if("include".equals(mode)){
                selected.removeAll(bypassProviders);
                if(selected.isEmpty())throw new IOException("Choose at least one app for Only selected apps.");
                if(!provider.isEmpty())selected.add(provider);
                for(String name:selected)builder.addAllowedApplication(name);
                event("log","VPN limited to "+selected.size()+" selected apps");
            }else{
                builder.addDisallowedApplication(getPackageName());
                for(String bypass:bypassProviders)builder.addDisallowedApplication(bypass);
                if("exclude".equals(mode))for(String name:selected)if(!name.equals(provider))try{builder.addDisallowedApplication(name);}catch(android.content.pm.PackageManager.NameNotFoundException removed){event("log","An excluded app is no longer installed");}
                if("exclude".equals(mode))event("log",selected.size()+" apps excluded from VPN");
            }
            retryable=true;
        }
        void pumpOut(ParcelFileDescriptor descriptor,DatagramSocket channel) {
            try {
                byte[] bytes=new byte[65539];
                StructPollfd poll=new StructPollfd();
                poll.fd=descriptor.getFileDescriptor(); poll.events=(short)OsConstants.POLLIN;
                StructPollfd[] descriptors={poll};
                DatagramPacket packet=new DatagramPacket(bytes,0);
                while(!closed.get() && !owner.cancelled.get()) {
                    if(Os.poll(descriptors,500)==0) continue;
                    int count;
                    try { int prefix=domainRouting?4:3;count=Os.read(poll.fd,bytes,prefix,bytes.length-prefix); }
                    catch(ErrnoException error) { if(error.errno==OsConstants.EAGAIN) continue; throw error; }
                    if(count<=0) throw new EOFException("VPN interface closed");
                    if(domainRouting){
 int route=packetRoute(bytes,4,count);if(route<0)continue;bytes[0]=0;bytes[1]=2;bytes[2]=(byte)route;bytes[3]=(byte)(route>>8);packet.setData(bytes,0,count+4);
 }else if(hopRouting) {
                        int route=packetRoute(bytes,3,count);
                        if(route<0)continue;
                        bytes[0]=0;bytes[1]=1;bytes[2]=(byte)route;packet.setData(bytes,0,count+3);
                    } else {
                        int route=exitUid>=0?packetRoute(bytes,3,count):1;
                        if(route<0)continue; // Never send an unidentified provider flow back into itself.
                        boolean raw=exitUid>=0 && route==0;
                        bytes[2]=0;packet.setData(bytes,raw?2:3,count+(raw?1:0));
                    }
                    if(monitorEnabled)appTraffic.observe(bytes,domainRouting?4:3,count,true);
                    channel.send(packet);
                }
            } catch(Exception error) { owner.transportFailure(this,"VPN send channel stopped: "+error.getMessage()); }
        }
        void pumpIn(ParcelFileDescriptor descriptor,DatagramSocket channel) {
            try {
                byte[] bytes=new byte[65535];
                DatagramPacket packet=new DatagramPacket(bytes,bytes.length);
                int unreachable=0;
                while(!closed.get() && !owner.cancelled.get()) {
                    packet.setLength(bytes.length);
                    try {
                        channel.receive(packet);
                        unreachable=0;
                    } catch(PortUnreachableException temporary) {
                        if(child!=null && !child.isAlive()) return;
                        if(++unreachable>=3) throw temporary;
                        SystemClock.sleep(100);
                        continue;
                    }
                    if(monitorEnabled)appTraffic.observe(bytes,0,packet.getLength(),false);
                    for(;;) {
                        try {
                            int written=Os.write(descriptor.getFileDescriptor(),bytes,0,packet.getLength());
                            if(written!=packet.getLength()) throw new IOException("Incomplete VPN packet write");
                            break;
                        } catch(ErrnoException error) {
                            if(error.errno!=OsConstants.EAGAIN) throw error;
                            StructPollfd poll=new StructPollfd();
                            poll.fd=descriptor.getFileDescriptor(); poll.events=(short)OsConstants.POLLOUT;
                            Os.poll(new StructPollfd[]{poll},500);
                            if(closed.get() || !owner.wanted()) return;
                        }
                    }
                }
            } catch(Exception error) { owner.transportFailure(this,"VPN receive channel stopped: "+error.getMessage()); }
        }
        boolean domainNeedsOwners(){if(exitUid>=0||!mainAppPolicy.mode.equals("all")||!profilePolicy.mode.equals("all"))return true;for(HopPolicy policy:hopPolicies)if(!policy.mode.equals("all"))return true;return false;}
        int packetRoute(byte[] packet,int start,int count) throws Exception {
            if(domainRouting && exitUid<0 && mainAppPolicy.mode.equals("all") && profilePolicy.mode.equals("all")) {boolean appRules=false;for(HopPolicy policy:hopPolicies)if(!policy.mode.equals("all"))appRules=true;if(!appRules)return (1<<hopPolicies.size())-1;}
            PacketFlow flow=PacketFlow.read(packet,start,count);if(flow==null)return -1;int offset=flow.offset,protocol=flow.protocol,sourcePort=flow.sourcePort,destinationPort=flow.destinationPort;InetAddress source=flow.source,destination=flow.destination;
            if(destinationPort==53)return 0;
            if(!domainRouting&&protocol==17&&destinationPort==443)return 0;
            String key=protocol+"/"+source+":"+sourcePort+"/"+destination+":"+destinationPort;
            if(protocol==6 && start+count>offset+13 && (packet[offset+13]&0x12)==2) owners.remove(key);
            Integer cached=owners.get(key);
            if(cached!=null) return cached;
            int uid;
            try {
                uid=Build.VERSION.SDK_INT>=29?getSystemService(ConnectivityManager.class).getConnectionOwnerUid(protocol,
                    new InetSocketAddress(source,sourcePort),new InetSocketAddress(destination,destinationPort)):LegacySocketOwner.lookup(protocol,source,sourcePort,destination,destinationPort);
            } catch(RuntimeException unavailable) {
                if(!unknownOwnerReported){unknownOwnerReported=true;event("log","App identity lookup unavailable ("+unavailable.getClass().getSimpleName()+"). Unclassified flows are blocked; the tunnel remains active.");}
                return domainRouting?1024|((1<<hopPolicies.size())-1):-1;
            }
            if(uid<0) {if(!unknownOwnerReported){unknownOwnerReported=true;event("log","Waiting for an app identity; unclassified flows are not allowed to skip hop rules");}return domainRouting?1024|((1<<hopPolicies.size())-1):-1;}
            boolean raw=uid==exitUid;
            int route=raw || !profilePolicy.applies(uid)?0:hopRouting?HopPolicy.mask(hopPolicies,uid):1;
 if(domainRouting){if(raw)route|=512;else if(!mainAppPolicy.applies(uid))route|=256;}
            if(protocol==6) owners.put(key,route);
            if(raw && !exitSeen) { exitSeen=true; event("log","Local proxy app routed through the VPN"); }
            return route;
        }
        void statistics(JSONObject record) {
            if(closed.get()||!owner.wanted())return;
            trafficSnapshots.put(owner.id,!"vpn".equals(owner.config.optString("mode"))?"Proxy-only session: per-app attribution is unavailable.":monitorEnabled?appTraffic.snapshot():"App monitoring paused.");
            long now=SystemClock.elapsedRealtime(),incoming=record.optLong("bytesIn"),outgoing=record.optLong("bytesOut");
            double seconds=lastTime==0?1:Math.max(.001,(now-lastTime)/1000.0);
            double down=Math.max(0,incoming-lastIn)*8/seconds/1000000.0;
            double up=Math.max(0,outgoing-lastOut)*8/seconds/1000000.0;
            lastTime=now; lastIn=incoming; lastOut=outgoing;
            event("stats",String.format(Locale.US,"↓ %.2f Mbps  ↑ %.2f Mbps\nReceived %.1f MB · Sent %.1f MB",down,up,incoming/1048576.0,outgoing/1048576.0));
        }
        synchronized void close() {
            if(!closed.compareAndSet(false,true)) return;
            trafficSnapshots.remove(owner.id);
            // Start independently of the stdout reader. EOF alone cannot stop
            // a wedged child, and runEngine may still be blocked in readLine.
            java.lang.Process process=child;
            new Thread(()->{
                try {
                    if(process!=null && !process.waitFor(8,TimeUnit.SECONDS)) {
                        event("log","Engine did not stop after disconnect; terminating it");
                        process.destroy();
                        if(!process.waitFor(2,TimeUnit.SECONDS)) process.destroyForcibly();
                    }
                } catch(InterruptedException error) {
                    Thread.currentThread().interrupt();
                    if(process!=null) process.destroyForcibly();
                } finally { engineStopped.countDown(); }
            },"Wayline-engine-stop").start();
            if(socket!=null) socket.close();
            if(tunnel!=null) try { tunnel.close(); } catch(IOException ignored) {}
            if(input!=null)try{input.write("{\"command\":\"disconnect\"}\n");input.flush();input.close();}catch(IOException ignored){try{input.close();}catch(IOException closed){}}
        }
        void awaitExit() {
            try { engineStopped.await(12,TimeUnit.SECONDS); }
            catch(InterruptedException error) { Thread.currentThread().interrupt(); }
        }
    }
    private synchronized void finish(Session session) {
        if(sessions.get(session.id)!=session)return;
        trafficSnapshots.remove(session.id);sessions.remove(session.id);admission.remove(session.id);statuses.remove(session.id);ports.remove(session.id);proxyPorts.remove(session.id);if(active==session){active=null;vpnProfile=null;}if(replacement!=null&&"vpn".equals(session.config.optString("mode"))){JSONObject next=replacement;replacement=null;queueSession(next);}JSONObject routed=routingReplacements.remove(session.id);if(routed!=null)queueSession(routed);
        running=!sessions.isEmpty();eventFor(session,"status","Disconnected");statuses.remove(session.id);
        if(!running&&replacement==null&&queuedStarts==0){stopForeground(STOP_FOREGROUND_REMOVE);stopSelf();}
    }
    private void eventFor(Session session,String type,String text){
        if(("status".equals(type)||"stats".equals(type)||"certificate".equals(type))&&!session.wanted()&&!"Disconnected".equals(text))return;
        text=text==null?"":text;for(String secret:session.secrets)if(!secret.isEmpty())text=text.replace(secret,"[redacted]");
        if("status".equals(type)||"error".equals(type)){statuses.put(session.id,text);if(!"Disconnected".equals(text))main.post(()->{if(running)foreground();});}
        if(!"stats".equals(type))synchronized(history){history.add(new SimpleDateFormat("HH:mm:ss",Locale.US).format(new Date())+" ["+session.config.optString("profileName","Profile")+"] "+text);while(history.size()>160)history.remove(0);}
        sendBroadcast(new Intent(EVENT).setPackage(getPackageName()).putExtra("profileId",session.id).putExtra("type",type).putExtra("message",text));
    }
    private void event(String type,String text) {
        text=text==null?"":text;
        Session session=active;
        if(session!=null) for(String secret:session.secrets) if(!secret.isEmpty()) text=text.replace(secret,"[redacted]");
        if(!"stats".equals(type)) synchronized(history) { history.add(new SimpleDateFormat("HH:mm:ss",Locale.US).format(new Date())+"  "+text); while(history.size()>160) history.remove(0); }
        if("status".equals(type)||"error".equals(type)) lastStatus=text;
        sendBroadcast(new Intent(EVENT).setPackage(getPackageName()).putExtra("type",type).putExtra("message",text));
    }
    @Override public void onRevoke() { Session session=active; if(session!=null) session.cancel(); super.onRevoke(); }
    @Override public void onDestroy() { vpnProfile=null;replacement=null;routingReplacements.clear();for(Session session:sessions.values())session.cancel(); super.onDestroy(); }
}
