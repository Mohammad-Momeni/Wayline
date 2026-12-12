package io.routeweave.app;
import android.app.Dialog;

import android.Manifest;
import android.app.Activity;
import android.app.AlertDialog;
import android.content.BroadcastReceiver;
import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.pm.PackageManager;
import android.content.pm.ResolveInfo;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.net.ConnectivityManager;
import android.net.LinkProperties;
import android.net.Uri;
import android.net.VpnService;
import android.os.Build;
import android.os.Bundle;
import android.text.InputType;
import android.text.TextUtils;
import android.view.Gravity;
import android.widget.HorizontalScrollView;
import android.view.View;
import android.view.ViewGroup;
import android.widget.ArrayAdapter;
import android.widget.Button;
import android.widget.CheckBox;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.Spinner;
import android.widget.TextView;
import android.widget.ImageView;
import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileOutputStream;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.InetAddress;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.concurrent.FutureTask;
import java.util.concurrent.TimeUnit;
import org.json.JSONArray;
import org.json.JSONObject;

public final class MainActivity extends Activity {
    private ProfileStore store;
    private JSONArray profiles;
    private JSONObject current;
    private int selected;
    private boolean loading,libraryImporting;
    private boolean profileRunning(){return current!=null && TunnelService.connected(current.optString("id"));}
    private CheckBox vpnProxy;private Spinner afterFilter;private TextView afterSummary;
    private LinearLayout editor, beforeList, afterList, connectionPage, chainPage, xraysPage, logsPage;
    private ArrayAdapter<String> profileNames;
    private String sessionPin="";
    private int certificateRetryToken,switchGeneration;private long certificateRequest;
    private String importName="";
    private Spinner profilePicker, mode, appFilter;
    private TextView appFilterSummary;
    private EditText name,gateway,port,username,password,realm,certificate,listen,dns;
    private CheckBox remember,reconnect,dnsAfter,mainVpn,mainHop,directDownload;
    private LinearLayout subscriptionTabs;
    private String selectedSubscription="*";private int xrayPage;
    private LinearLayout xrayList;
    private TextView status,log,flow,stats;
    private Button connect,disconnect;
    private final ArrayList<Button> navigationButtons=new ArrayList<>();
    private JSONObject awaitingConfig;
    private String pendingExport;
    private static final int PICK_XRAY = 5;
    private String xrayTarget;
    private TextView xrayStatus;
    private boolean dark;
    private int teal=Color.rgb(17,109,102),ink=Color.rgb(28,41,62);
    private final BroadcastReceiver receiver=new BroadcastReceiver() {
        @Override public void onReceive(Context c,Intent intent) {
            String type=intent.getStringExtra("type"), message=intent.getStringExtra("message");String origin=intent.getStringExtra("profileId");if(origin!=null && current!=null && !origin.equals(current.optString("id"))){refreshLog();return;}
            if("stats".equals(type)){stats.setText(message);stats.setVisibility(message==null||message.isEmpty()?View.GONE:View.VISIBLE);} else { refreshStatus(); refreshLog(); }
            if("certificate".equals(type)) certificateDecision();
        }
    };
    @Override public void onCreate(Bundle saved) {
        dark=getSharedPreferences("appearance",MODE_PRIVATE).getBoolean("dark",true);
        setTheme(dark ? android.R.style.Theme_Material_NoActionBar : android.R.style.Theme_Material_Light_NoActionBar);
        ink=Color.parseColor(dark ? "#E4EDF7" : "#1C293E");
        teal=Color.parseColor(dark ? "#53D9C3" : "#116D66");
        super.onCreate(saved); getWindow().setStatusBarColor(Color.parseColor(dark?"#101823":"#F1F5F8")); getWindow().setNavigationBarColor(Color.parseColor(dark?"#101823":"#F1F5F8"));
        store=new ProfileStore(this);
        try { profiles=store.load(); } catch(Exception e) { profiles=new JSONArray(); try { profiles.put(ProfileStore.defaults()); } catch(Exception ignored) {} error("Saved profiles could not be loaded: "+e.getMessage()); }
        LinearLayout page=new LinearLayout(this); page.setOrientation(LinearLayout.VERTICAL); page.setBackgroundColor(Color.parseColor(dark?"#101823":"#F1F5F8")); page.setPadding(dp(18),dp(12),dp(18),dp(10));
        // Keep content below Android's system bars with target SDK 36 edge-to-edge behavior.
        page.setOnApplyWindowInsetsListener((view,insets)->{ view.setPadding(dp(18)+insets.getSystemWindowInsetLeft(),dp(12)+insets.getSystemWindowInsetTop(),dp(18)+insets.getSystemWindowInsetRight(),dp(10)+insets.getSystemWindowInsetBottom()); return insets; });
        LinearLayout header=row();
        ImageView icon=new ImageView(this);icon.setImageResource(getResources().getIdentifier("wayline","drawable",getPackageName()));
        header.addView(icon,new LinearLayout.LayoutParams(dp(42),dp(42)));
        TextView heading=text("Wayline",22,true); heading.setTextColor(teal); header.addView(heading,new LinearLayout.LayoutParams(0,-2,1));
        Button appearance=button(dark?"Light":"Dark",()->{
            if(libraryImporting)throw new Exception("Wait for the current import to finish before changing the theme.");
            if(!profileRunning())saveCurrent();getSharedPreferences("appearance",MODE_PRIVATE).edit().putBoolean("dark",!dark).commit();recreate();
        });appearance.setContentDescription("Switch colour theme");header.addView(appearance,new LinearLayout.LayoutParams(-2,-2));
        page.addView(header); page.addView(text("Version "+appVersion()+" · VPN",12,false));
        status=text("Disconnected",14,true);page.addView(status);stats=text("",12,false);stats.setVisibility(View.GONE);page.addView(stats);
        LinearLayout navigation=row();
        for(String title:new String[]{"Connection","Chain","Xrays","Logs"}){
            Button tab=button(title,()->selectPage(title));tab.setTextSize(12);navigationButtons.add(tab);
            LinearLayout.LayoutParams item=new LinearLayout.LayoutParams(-2,-2);item.setMargins(0,dp(4),dp(6),dp(8));navigation.addView(tab,item);
        }
        HorizontalScrollView navigationScroll=new HorizontalScrollView(this);navigationScroll.setHorizontalScrollBarEnabled(false);navigationScroll.addView(navigation);page.addView(navigationScroll,new LinearLayout.LayoutParams(-1,-2));
        ScrollView scroll=new ScrollView(this);scroll.setFillViewport(true);
        LinearLayout pages=new LinearLayout(this);pages.setOrientation(1);scroll.addView(pages);page.addView(scroll,new LinearLayout.LayoutParams(-1,0,1));
        connectionPage=newPage(pages);chainPage=newPage(pages);xraysPage=newPage(pages);logsPage=newPage(pages);
        editor=connectionPage;
        editor.addView(label("VPN profiles"));profilePicker=new Spinner(this);editor.addView(profilePicker);
        LinearLayout profileButtons=row();profileButtons.addView(button("New",()->newProfile()),weighted());profileButtons.addView(button("Rename",()->renameProfile()),weighted());profileButtons.addView(button("Save",()->{saveCurrent();android.widget.Toast.makeText(this,"Profile saved",0).show();}),weighted());editor.addView(profileButtons);
        editor.addView(button("Duplicate combination",()->duplicateCombination()));
        name=field("Profile name",false,false);
        mainVpn=new CheckBox(this);mainVpn.setText("Enable main VPN hop (Fortinet SSL-VPN)");mainVpn.setChecked(true);mainVpn.setOnCheckedChangeListener((v,checked)->{if(mainHop!=null)mainHop.setChecked(checked);updateFlow();});editor.addView(mainVpn);
        mode=new Spinner(this);mode.setAdapter(adapter(new String[]{"Proxy only","VPN · device traffic"}));editor.addView(label("Traffic mode"));editor.addView(mode);
        gateway=field("Gateway",false,false);port=field("Gateway port",false,true);username=field("Username",false,false);password=field("Password",true,false);
        remember=new CheckBox(this);remember.setText("Remember password securely");editor.addView(remember);
        page.addView(button("Active connections",()->showSessions()));
        page.addView(liveTool("Traffic monitor",()->showTrafficMonitor()));page.addView(liveTool("Shortcuts and quick actions",()->showShortcutSettings()));

        reconnect=new CheckBox(this);reconnect.setText("Auto reconnect");editor.addView(reconnect);
        vpnProxy=new CheckBox(this);vpnProxy.setText("Enable local proxy while in VPN mode");editor.addView(vpnProxy);
        editor.addView(label("Apps using all After hops"));afterFilter=new Spinner(this);afterFilter.setAdapter(adapter(new String[]{"All apps","Only selected apps","Exclude selected apps"}));editor.addView(afterFilter);afterSummary=text("",12,false);editor.addView(afterSummary);editor.addView(button("Choose After-chain apps",()->{java.util.LinkedHashSet<String> selectedApps=new java.util.LinkedHashSet<>();JSONArray apps=current.optJSONArray("afterFilterApps");if(apps!=null)for(int i=0;i<apps.length();i++)selectedApps.add(apps.optString(i));AppPicker.show(this,"After-chain app selection",selectedApps,true,packages->attempt(()->{JSONArray result=new JSONArray();for(String value:packages)result.put(value);current.put("afterFilterApps",result);store.save(profiles);afterSummary.setText(result.length()+" apps selected");rulesChanged();}));}));editor.addView(text("Apps skipping After hops still use the main VPN. Individual hop rules also apply. Proxy requests use the full chain.",12,false));
        editor.addView(label("Apps using the VPN"));appFilter=new Spinner(this);appFilter.setAdapter(adapter(new String[]{"All apps","Only selected apps","Exclude selected apps"}));editor.addView(appFilter);appFilterSummary=text("",12,false);editor.addView(appFilterSummary);editor.addView(button("Choose apps",()->chooseFilteredApps()));editor.addView(text("Applies in VPN mode. Other apps use their normal connection. For Google Play with selected-app rules, also select Google Play services and Download Manager in the VPN and relevant After hops.",12,false));
        LinearLayout advanced=new LinearLayout(this);advanced.setOrientation(1);advanced.setVisibility(View.GONE);
        editor.addView(button("Connection domain rules…",()->DomainRules.show(this,"Connection domain rules",current.optJSONObject("domainPolicy"),true,current.optJSONArray("directDns"),policy->{current.put("directDns",policy.optJSONArray("directDns"));policy.remove("directDns");current.put("domainPolicy",policy);store.save(profiles);rulesChanged();})));editor.addView(button("After-chain domain rules…",()->DomainRules.show(this,"After-chain domain rules",current.optJSONObject("afterDomainPolicy"),false,policy->{current.put("afterDomainPolicy",policy);store.save(profiles);rulesChanged();})));editor.addView(text("Domain rules override app selection for named destinations. Before hops remain shared by the VPN tunnel.",12,false));
        Button expand=button("Advanced options  ▾",()->advanced.setVisibility(advanced.getVisibility()==View.GONE?View.VISIBLE:View.GONE));expand.setTag("live-view");editor.addView(expand);editor.addView(advanced);
        editor=advanced;
        realm=field("Realm",false,false);listen=field("Local proxy port",false,true);certificate=field("Trusted SHA-256 fingerprint",false,false);dns=field("DNS override · IPv4 addresses",false,false);
        dnsAfter=new CheckBox(this);dnsAfter.setText("Resolve public DNS through After hops");editor.addView(dnsAfter);
        editor.addView(text("Uses the full After chain for public DNS (1.1.1.1, or your DNS override). Gateway search domains stay on the VPN. External local proxy apps keep raw VPN DNS to avoid a loop.",12,false));
        editor.addView(button("Manage trusted certificates",()->manageCertificates()));
        editor=connectionPage;
        LinearLayout files=row();files.addView(button("Import",()->importProfile()),weighted());files.addView(button("Export",()->exportProfile()),weighted());files.addView(button("Delete",()->deleteProfile()),weighted());editor.addView(files);
        editor=chainPage;editor.addView(text("Traffic chain",23,true));editor.addView(text("Enabled hops run from top to bottom. Add saved Xrays from the Xrays page.",13,false));
        beforeList=new LinearLayout(this);beforeList.setOrientation(1);afterList=new LinearLayout(this);afterList.setOrientation(1);
        editor.addView(label("Before VPN"));editor.addView(beforeList);editor.addView(button("Add entry proxy",()->editHop("before",-1)));
        mainHop=new CheckBox(this);mainHop.setChecked(mainVpn.isChecked());mainHop.setText("Main VPN hop · Fortinet SSL-VPN");mainHop.setOnCheckedChangeListener((v,checked)->mainVpn.setChecked(checked));editor.addView(mainHop);
        editor.addView(label("After VPN"));editor.addView(afterList);editor.addView(button("Add exit proxy",()->editHop("after",-1)));
        flow=text("",13,true);flow.setPadding(dp(14),dp(14),dp(14),dp(14));GradientDrawable bg=new GradientDrawable();bg.setColor(Color.parseColor(dark?"#20352F":"#E3F4EF"));bg.setCornerRadius(dp(12));flow.setBackground(bg);editor.addView(flow);
        editor.addView(text("For a proxy running on this phone, use VPN mode and choose its app in the After hop settings. Local app routing requires Android 10+.",12,false));
        editor=xraysPage;editor.addView(text("Your Xrays",23,true));editor.addView(text("Save configurations by name. Enable one or combine several in your chain.",13,false));
        directDownload=new CheckBox(this);directDownload.setText("Download directly (skip Wayline connection)");directDownload.setChecked(getSharedPreferences("network",MODE_PRIVATE).getBoolean("subscriptionDirect",false));directDownload.setOnCheckedChangeListener((v,checked)->getSharedPreferences("network",MODE_PRIVATE).edit().putBoolean("subscriptionDirect",checked).apply());editor.addView(directDownload);
        subscriptionTabs=row();HorizontalScrollView subScroll=new HorizontalScrollView(this);subScroll.setHorizontalScrollBarEnabled(false);subScroll.addView(subscriptionTabs);editor.addView(subScroll);
        xrayStatus=text("",12,false);editor.addView(xrayStatus);xrayList=new LinearLayout(this);xrayList.setOrientation(1);editor.addView(xrayList);
        LinearLayout imports=row();imports.addView(button("Paste",()->pasteXray()),weighted());imports.addView(button("Share link",()->enterXray()),weighted());imports.addView(button("JSON file",()->pickXray()),weighted());editor.addView(imports);editor.addView(button("Subscription / node list",()->enterLibrary()));editor.addView(button("Refresh subscriptions",()->refreshSubscriptions()));editor.addView(button("Manage subscriptions",()->SubscriptionManager.show(this,current,dark,()->libraryImporting,routes->{store.save(profiles);selectedSubscription="*";refreshHops();if(routes)rulesChanged();},(url,done)->importLibrary(url,current.getString("id"),done))));
        editor=logsPage;editor.addView(text("Connection logs",23,true));
        LinearLayout logActions=row();logActions.addView(button("Copy logs",()->copy(log.getText().toString())),weighted());logActions.addView(button("Clear logs",()->{synchronized(TunnelService.history){TunnelService.history.clear();}refreshLog();}),weighted());editor.addView(logActions);
        log=text("",12,false);log.setTypeface(Typeface.MONOSPACE);log.setTextIsSelectable(true);editor.addView(log);
        editor.addView(button("Copy certificate fingerprint",()->{if(TunnelService.certificates.getOrDefault(current.optString("id"),"").isEmpty())throw new Exception("No certificate has been reported.");copy(TunnelService.certificates.getOrDefault(current.optString("id"),""));}));
        editor=connectionPage;
        LinearLayout actions=row();connect=button("Connect",()->connect());connect.setTextColor(Color.parseColor(dark?"#101823":"#FFFFFF"));connect.setBackgroundTintList(android.content.res.ColorStateList.valueOf(teal));disconnect=button("Disconnect",()->stopServiceSession());actions.addView(connect,weighted());actions.addView(disconnect,weighted());page.addView(actions);page.addView(button("Switch profile…",()->switchProfile()));page.addView(button("VPN switching settings",()->{String[] values={"refuse","switch","ask"};String selected=getSharedPreferences("appearance",0).getString("vpnConflict","refuse");new AlertDialog.Builder(this).setTitle("When another VPN profile is active").setSingleChoiceItems(new String[]{"Refuse connection","Switch automatically","Ask before switching"},selected.equals("switch")?1:selected.equals("ask")?2:0,(d,index)->{getSharedPreferences("appearance",0).edit().putString("vpnConflict",values[index]).apply();d.dismiss();}).setNegativeButton("Cancel",null).show();}));
        try{selectPage("Connection");}catch(Exception ignored){}
        for(Spinner control:new Spinner[]{profilePicker,mode,appFilter})styleSpinner(control);
        setContentView(page);
        profilePicker.setOnItemSelectedListener(new android.widget.AdapterView.OnItemSelectedListener() {
            public void onNothingSelected(android.widget.AdapterView<?> p) {}
            public void onItemSelected(android.widget.AdapterView<?> p,View v,int position,long id) { if(!loading && position!=selected) attempt(()->{if(!profileRunning())saveCurrent();loadProfile(position);}); }
        });
        appFilter.setOnItemSelectedListener(new android.widget.AdapterView.OnItemSelectedListener(){public void onNothingSelected(android.widget.AdapterView<?> v){}public void onItemSelected(android.widget.AdapterView<?> v,View row,int pos,long id){if(!loading&&current!=null&&!current.optString("appFilterMode","all").equals(pos==1?"include":pos==2?"exclude":"all"))attempt(()->rulesChanged());}});
        afterFilter.setOnItemSelectedListener(new android.widget.AdapterView.OnItemSelectedListener(){public void onNothingSelected(android.widget.AdapterView<?> v){}public void onItemSelected(android.widget.AdapterView<?> v,View row,int pos,long id){if(!loading&&current!=null&&!current.optString("afterFilterMode","all").equals(pos==1?"include":pos==2?"exclude":"all"))attempt(()->rulesChanged());}});
        mode.setOnItemSelectedListener(new android.widget.AdapterView.OnItemSelectedListener() {
            public void onNothingSelected(android.widget.AdapterView<?> p) {} public void onItemSelected(android.widget.AdapterView<?> p,View v,int n,long id) { updateFlow(); }
        });
        if (saved != null) xrayTarget=saved.getString("xrayTarget");
        refreshPicker(saved == null ? 0 : Math.min(saved.getInt("profileIndex"),profiles.length()-1)); refreshStatus(); refreshLog();Object retained=getLastNonConfigurationInstance();if(retained instanceof String)password.setText((String)retained);
    }
    @Override public Object onRetainNonConfigurationInstance(){return password.getText().toString();}
    @Override protected void onSaveInstanceState(Bundle state) {
        super.onSaveInstanceState(state);
        state.putInt("profileIndex", selected);
        state.putString("xrayTarget", xrayTarget);
    }
    @Override protected void onResume() { super.onResume(); IntentFilter filter=new IntentFilter(TunnelService.EVENT); if(Build.VERSION.SDK_INT>=33) registerReceiver(receiver,filter,Context.RECEIVER_NOT_EXPORTED); else registerReceiver(receiver,filter); refreshStatus(); refreshLog(); }
    @Override protected void onPause() { unregisterReceiver(receiver); super.onPause(); }
    private LinearLayout newPage(LinearLayout parent){LinearLayout result=new LinearLayout(this);result.setOrientation(1);parent.addView(result,new LinearLayout.LayoutParams(-1,-2));return result;}
    private void selectPage(String title)throws Exception{
        if(current!=null&&!loading&&!profileRunning() && !libraryImporting)saveCurrent();
        if(connectionPage==null)return;
        for(Button tab:navigationButtons)tab.setSelected(title.contentEquals(tab.getText()));
        connectionPage.setVisibility("Connection".equals(title)?View.VISIBLE:View.GONE);
        chainPage.setVisibility("Chain".equals(title)?View.VISIBLE:View.GONE);
        xraysPage.setVisibility("Xrays".equals(title)?View.VISIBLE:View.GONE);
        logsPage.setVisibility("Logs".equals(title)?View.VISIBLE:View.GONE);
    }
    private void refreshProfileNames(){if(profileNames==null)return;loading=true;profileNames.setNotifyOnChange(false);profileNames.clear();for(int i=0;i<profiles.length();i++)profileNames.add(profiles.optJSONObject(i).optString("name","Connection"));profileNames.notifyDataSetChanged();profilePicker.setSelection(selected);loading=false;}
    private void renameProfile()throws Exception{EditText title=InputFields.create(this);title.setText(name.getText());AlertDialog dialog=new AlertDialog.Builder(this).setTitle("Rename VPN profile").setView(title).setNegativeButton("Cancel",null).setPositiveButton("Rename",null).create();dialog.setOnShowListener(d->dialog.getButton(-1).setOnClickListener(v->attempt(()->{String value=title.getText().toString().trim();if(value.isEmpty())throw new Exception("Enter a name.");name.setText(value);current.put("name",value);store.save(profiles);refreshProfileNames();dialog.dismiss();})));dialog.show();}
    private String guessXrayName(String text){try{String clean=text.trim().replace("\\://","://");if(clean.startsWith("vmess://")){String data=clean.substring(8);return new JSONObject(new String(android.util.Base64.decode(data,android.util.Base64.DEFAULT),StandardCharsets.UTF_8)).optString("ps","");}String fragment=Uri.parse(clean).getFragment();return fragment==null?"":fragment;}catch(Exception e){return "";}}
    private void manageCertificates()throws Exception{JSONArray trusted=current.optJSONArray("trustedCertificates");if(trusted==null||trusted.length()==0){error("No remembered certificate fingerprints for this profile.");return;}String[] values=new String[trusted.length()];for(int i=0;i<values.length;i++)values[i]=trusted.getString(i);new AlertDialog.Builder(this).setTitle("Trusted fingerprints · tap to remove").setItems(values,(d,n)->attempt(()->{trusted.remove(n);store.save(profiles);})).setNegativeButton("Done",null).show();}
    private void certificateDecision(){
        String fingerprint=TunnelService.certificates.getOrDefault(current.optString("id"),"");if(!fingerprint.matches("[0-9a-f]{64}"))return;String profileId=current.optString("id");certificateRequest=ConnectionIntent.shared.current(profileId);
        LinearLayout panel=new LinearLayout(this);panel.setPadding(dp(20),dp(8),dp(20),dp(8));panel.setOrientation(1);panel.addView(text("The gateway certificate could not be verified. Proceed only if you recognize or independently verified this SHA-256 fingerprint.",14,false));TextView value=text(fingerprint,13,true);value.setTextIsSelectable(true);panel.addView(value);CheckBox rememberTrust=new CheckBox(this);rememberTrust.setText("Remember this fingerprint for this VPN profile");panel.addView(rememberTrust);
        new AlertDialog.Builder(this).setTitle("Gateway certificate").setView(panel).setNegativeButton("Cancel",null).setNeutralButton("Copy",(d,w)->copy(fingerprint)).setPositiveButton("Proceed",(d,w)->attempt(()->{
            if(!profileId.equals(current.optString("id")))return;
            if(rememberTrust.isChecked()){JSONArray list=current.optJSONArray("trustedCertificates");if(list==null)list=new JSONArray();boolean found=false;for(int i=0;i<list.length();i++)found|=fingerprint.equals(list.optString(i));if(!found){if(list.length()>=31)throw new Exception("Remove an old fingerprint first.");list.put(fingerprint);}current.put("trustedCertificates",list);store.save(profiles);}else sessionPin=fingerprint;
            retryCertificate(profileId,0,++certificateRetryToken);
        })).show();
    }
    private void retryCertificate(String profileId,int attempt,int token){if(token!=certificateRetryToken||!ConnectionIntent.shared.allowed(profileId,certificateRequest))return;if(!profileId.equals(current.optString("id")))return;if(!profileRunning()){attempt(()->connect());return;}if(attempt<150)new android.os.Handler(getMainLooper()).postDelayed(()->retryCertificate(profileId,attempt+1,token),100);else error("Disconnect the current session and connect again.");}
    private String appVersion() {
        try { return getPackageManager().getPackageInfo(getPackageName(),0).versionName; }
        catch(PackageManager.NameNotFoundException error) { return "unknown"; }
    }
    private int dp(int n) { return (int)(n*getResources().getDisplayMetrics().density+0.5f); }
    private TextView text(String s,int size,boolean bold) { TextView v=new TextView(this); v.setText(s); v.setTextSize(size); v.setTextColor(ink); v.setPadding(0,dp(2),0,dp(6)); if(bold)v.setTypeface(null,Typeface.BOLD); return v; }
    private TextView label(String s) { TextView label=text(s,12,true);label.setPadding(0,dp(8),0,dp(4));return label; }
    private LinearLayout row() { LinearLayout row=new LinearLayout(this); row.setOrientation(0);row.setBaselineAligned(false);row.setGravity(Gravity.CENTER_VERTICAL); return row; }
    private LinearLayout.LayoutParams weighted() { LinearLayout.LayoutParams p=new LinearLayout.LayoutParams(0,-2,1); p.setMargins(0,dp(3),dp(4),dp(3)); return p; }
    private GradientDrawable surface(String fill,String border,int radius){
        GradientDrawable drawable=new GradientDrawable();drawable.setColor(Color.parseColor(fill));drawable.setCornerRadius(dp(radius));drawable.setStroke(dp(1),Color.parseColor(border));return drawable;
    }
    private Button button(String title,Work action) {
        // Start without the device/OEM button style: its implicit minimum width,
        // baseline and insets otherwise override compact rows on some phones.
        Button button=new Button(this,null,0);
        button.setText(title);button.setAllCaps(false);if(title.startsWith("Connection domain")||title.startsWith("After-chain domain")||title.equals("Choose apps")||title.equals("Choose After-chain apps"))button.setTag("routing-ui");button.setTextSize(13);
        button.setTypeface(Typeface.create("sans-serif-medium",Typeface.NORMAL));
        button.setSingleLine(true);button.setEllipsize(TextUtils.TruncateAt.END);
        button.setIncludeFontPadding(false);button.setGravity(Gravity.CENTER);
        button.setMinWidth(0);button.setMinimumWidth(0);
        button.setMinHeight(dp(44));button.setMinimumHeight(dp(44));
        button.setPadding(dp(12),dp(10),dp(12),dp(10));
        button.setBackgroundTintList(null);button.setStateListAnimator(null);
        button.setTextColor(new android.content.res.ColorStateList(
            new int[][]{new int[]{-android.R.attr.state_enabled},new int[]{android.R.attr.state_selected},new int[]{}},
            new int[]{Color.parseColor(dark?"#778A9E":"#6D7C8B"),teal,ink}));
        android.graphics.drawable.StateListDrawable states=new android.graphics.drawable.StateListDrawable();
        states.addState(new int[]{android.R.attr.state_selected},surface(dark?"#193A39":"#DDF2EA",dark?"#58BCA5":"#238570",10));
        states.addState(new int[]{},surface(dark?"#1D2937":"#FFFFFF",dark?"#334356":"#D5DFE8",10));
        button.setBackground(new android.graphics.drawable.RippleDrawable(
            android.content.res.ColorStateList.valueOf(Color.parseColor(dark?"#40565B":"#C6E9E1")),states,null));
        if("↑".equals(title)||"×".equals(title)){button.setMinWidth(dp(44));button.setMinimumWidth(dp(44));}
        button.setOnClickListener(v->attempt(title,action));
        return button;
    }
    private EditText field(String title,boolean secret,boolean number) {
        editor.addView(label(title));EditText field=InputFields.create(this);
        field.setSingleLine(true);field.setTextSize(14);field.setIncludeFontPadding(false);
        field.setInputType(number?InputType.TYPE_CLASS_NUMBER:secret?InputType.TYPE_CLASS_TEXT|InputType.TYPE_TEXT_VARIATION_PASSWORD:InputType.TYPE_CLASS_TEXT|InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS);
        field.setTypeface(Typeface.create("sans-serif",Typeface.NORMAL));field.setTextColor(ink);
        field.setPadding(dp(12),dp(12),dp(12),dp(12));field.setMinimumHeight(dp(48));
        field.setBackgroundTintList(null);field.setBackground(surface(dark?"#142132":"#FFFFFF",dark?"#334356":"#D5DFE8",10));
        LinearLayout.LayoutParams layout=new LinearLayout.LayoutParams(-1,-2);layout.setMargins(0,0,0,dp(5));editor.addView(field,layout);return field;
    }
    private ArrayAdapter<String> adapter(String[] values) {
        // ArrayAdapter(array) wraps Arrays.asList: clear() then throws a
        // message-less UnsupportedOperationException during Save/Connect.
        return new ProfileAdapter(this,values){
            private View style(View view){
                TextView label=(TextView)view;label.setTextSize(14);label.setTextColor(ink);
                label.setTypeface(Typeface.create("sans-serif",Typeface.NORMAL));
                label.setSingleLine(true);label.setEllipsize(TextUtils.TruncateAt.END);
                label.setGravity(Gravity.CENTER_VERTICAL);label.setMinHeight(dp(44));label.setCompoundDrawables(null,null,null,null);
                label.setPadding(dp(10),dp(8),dp(10),dp(8));return label;
            }
            @Override public View getView(int position,View reusable,ViewGroup parent){
                TextView label=(TextView)style(super.getView(position,reusable,parent));
                int arrow=getResources().getIdentifier("wayline_chevron","drawable",getPackageName());
                if(arrow!=0)label.setCompoundDrawablesRelativeWithIntrinsicBounds(null,null,getDrawable(arrow),null);
                return label;
            }
            @Override public View getDropDownView(int position,View reusable,ViewGroup parent){return style(super.getDropDownView(position,reusable,parent));}
        };
    }
    private void styleSpinner(Spinner control){
        control.setMinimumHeight(dp(44));control.setPadding(dp(2),0,dp(2),0);
        control.setBackgroundTintList(null);
        control.setBackground(surface(dark?"#142132":"#FFFFFF",dark?"#334356":"#D5DFE8",10));
        control.setPopupBackgroundDrawable(surface(dark?"#142132":"#FFFFFF",dark?"#334356":"#D5DFE8",10));
    }
    interface Work { void run() throws Exception; }
    private void attempt(Work work){attempt("Update settings",work);}
    private void attempt(String action,Work work){try{work.run();}catch(Exception error){reportFailure(action,error);}}
    private void reportFailure(String action,Throwable failure){
        String detail=failure.getMessage();
        String message=action+": "+failure.getClass().getSimpleName()+(detail==null||detail.trim().isEmpty()?"":": "+detail);
        for(StackTraceElement frame:failure.getStackTrace())if(frame.getClassName().startsWith("io.routeweave.app.")){message+="\n"+frame.getMethodName()+" · "+frame.getFileName()+":"+frame.getLineNumber();break;}
        if(password!=null&&password.length()>0)message=message.replace(password.getText().toString(),"[redacted]");
        if(current!=null)for(String side:new String[]{"before","after"}){JSONArray hops=current.optJSONArray(side);if(hops!=null)for(int i=0;i<hops.length();i++){JSONObject hop=hops.optJSONObject(i);if(hop==null)continue;String secret=hop.optString("password");if(!secret.isEmpty())message=message.replace(secret,"[redacted]");}}
        if(message.length()>1200)message=message.substring(0,1200);
        synchronized(TunnelService.history){TunnelService.history.add(new java.text.SimpleDateFormat("HH:mm:ss",java.util.Locale.US).format(new java.util.Date())+"  "+message);while(TunnelService.history.size()>160)TunnelService.history.remove(0);}
        refreshLog();error(message);
    }
    private void error(String message) { new AlertDialog.Builder(this).setTitle("Wayline").setMessage(message==null||message.trim().isEmpty()?"The action could not be completed. Open Logs for details.":message).setPositiveButton("OK",null).show(); }
    private void copy(String value) { getSystemService(ClipboardManager.class).setPrimaryClip(ClipData.newPlainText("Wayline certificate fingerprint",value)); }
    private void refreshPicker(int index) {
        loading=true; String[] names=new String[profiles.length()]; for(int i=0;i<names.length;i++)names[i]=profiles.optJSONObject(i).optString("name","Connection"); profileNames=adapter(names);profilePicker.setAdapter(profileNames); profilePicker.setSelection(index); loading=false; attempt(()->loadProfile(index));
    }
    private String readSecret(String id) { try{return store.getSecret(id);}catch(Exception e){ error("A saved credential is unavailable. Enter it again. "+e.getMessage()); return "";} }
    private void loadProfile(int index) throws Exception {
        selected=index; current=profiles.getJSONObject(index); selectedSubscription="*";loading=true;mainVpn.setChecked(current.optBoolean("mainVpnEnabled",true));
        name.setText(current.optString("name")); gateway.setText(current.optString("gateway")); port.setText(""+current.optInt("port",443)); username.setText(current.optString("username")); realm.setText(current.optString("realm")); certificate.setText(current.optString("certificateSha256")); listen.setText(""+TunnelService.ports.getOrDefault(current.optString("id"),current.optInt("listenPort",1080))); mode.setSelection("vpn".equals(current.optString("mode"))?1:0); remember.setChecked(current.optBoolean("rememberPassword")); password.setText(current.optBoolean("rememberPassword")?readSecret(current.getString("id")):"");
        JSONArray a=current.optJSONArray("dns"); StringBuilder servers=new StringBuilder(); if(a!=null)for(int i=0;i<a.length();i++){if(i>0)servers.append(", ");servers.append(a.getString(i));}dns.setText(servers.toString());
        dnsAfter.setChecked(current.optBoolean("androidDnsAfter",true));reconnect.setChecked(current.optBoolean("autoReconnect"));String filter=current.optString("appFilterMode","all");appFilter.setSelection("include".equals(filter)?1:"exclude".equals(filter)?2:0);refreshAppSummary();
        showXray();
        loading=false; refreshHops(); updateFlow();
        vpnProxy.setChecked(current.optBoolean("vpnProxyEnabled",true));afterFilter.setSelection("include".equals(current.optString("afterFilterMode"))?1:"exclude".equals(current.optString("afterFilterMode"))?2:0);JSONArray selectedAfter=current.optJSONArray("afterFilterApps");afterSummary.setText((selectedAfter==null?0:selectedAfter.length())+" apps selected");refreshStatus();
    }
    private void newProfile() throws Exception { saveCurrent();JSONObject p=ProfileStore.defaults(); p.put("name","New connection"); p.put("gateway",""); p.put("username",""); profiles.put(p);store.save(profiles); refreshPicker(profiles.length()-1); }
    private void deleteProfile() { if(profileRunning())return; new AlertDialog.Builder(this).setTitle("Delete profile?").setMessage("Remove this profile and its credentials from this device?").setNegativeButton("Cancel",null).setPositiveButton("Delete",(d,w)->attempt(()->{JSONArray removed=xrays();store.remove(current); profiles.remove(selected); if(profiles.length()==0)profiles.put(ProfileStore.defaults());store.save(profiles);for(int i=0;i<removed.length();i++){File file=xrayFile(removed.getJSONObject(i));if(file!=null)file.delete();}refreshPicker(0);})).show(); }
    private int number(EditText field) throws Exception { int n;try{n=Integer.parseInt(field.getText().toString());}catch(Exception e){throw new Exception("Enter a valid port number.");}if(n<1||n>65535)throw new Exception("Ports must be from 1 to 65535.");return n; }
    private void saveCurrent() throws Exception {
        if(profileRunning())throw new Exception("Disconnect before editing profiles.");
        if(name.getText().toString().trim().isEmpty())throw new Exception("Enter a profile name.");
        current.put("vpnProxyEnabled",vpnProxy.isChecked()).put("afterFilterMode",afterFilter.getSelectedItemPosition()==1?"include":afterFilter.getSelectedItemPosition()==2?"exclude":"all");
        if(!current.optString("gateway").equals(gateway.getText().toString().trim())||current.optInt("port",443)!=number(port))current.remove("trustedCertificates");
        current.put("name",name.getText().toString().trim()).put("gateway",gateway.getText().toString().trim()).put("port",number(port)).put("username",username.getText().toString().trim()).put("realm",realm.getText().toString().trim()).put("certificateSha256",certificate.getText().toString().trim()).put("mode",mode.getSelectedItemPosition()==1?"vpn":"proxy").put("listenPort",number(listen)).put("rememberPassword",remember.isChecked());
        JSONArray servers=new JSONArray();for(String s:dns.getText().toString().split("[,;\\s]+"))if(!s.isEmpty())servers.put(s);current.put("dns",servers);
        current.put("mainVpnEnabled",mainVpn.isChecked());current.put("androidDnsAfter",dnsAfter.isChecked());current.put("autoReconnect",reconnect.isChecked());current.put("appFilterMode",appFilter.getSelectedItemPosition()==1?"include":appFilter.getSelectedItemPosition()==2?"exclude":"all");
        store.putSecret(current.getString("id"),remember.isChecked()?password.getText().toString():"");
        for(String side:new String[]{"before","after"}) { JSONArray hops=hops(side);for(int i=0;i<hops.length();i++){JSONObject h=hops.getJSONObject(i);if(h.has("password")){String secret=h.optString("password");store.putSecret(h.getString("id"),secret);h.put("rememberPassword",!secret.isEmpty());h.remove("password");}} }
        store.save(profiles);refreshProfileNames();
    }
    private JSONArray hops(String side) throws Exception { JSONArray a=current.optJSONArray(side);if(a==null){a=new JSONArray();current.put(side,a);}return a; }
    private void refreshHops() throws Exception { renderHops("before",beforeList);renderHops("after",afterList);updateFlow();enable(chainPage,true);if(mainHop!=null)mainHop.setEnabled(!profileRunning()); }
    private void renderHops(String side,LinearLayout panel) throws Exception {
        panel.removeAllViews();JSONArray a=hops(side);
        if(a.length()==0)panel.addView(text("None",12,false));
        for(int i=0;i<a.length();i++){
            final int index=i;
            JSONObject h=a.getJSONObject(i);
            LinearLayout row=row();
            CheckBox enabled=new CheckBox(this);
            enabled.setChecked(h.optBoolean("enabled",true));
            enabled.setContentDescription("Enable "+h.optString("host")+" proxy");
            enabled.setOnCheckedChangeListener((v,checked)->attempt(()->{h.put("enabled",checked);store.save(profiles);updateFlow();renderXrays();rulesChanged();}));
            row.addView(enabled);
            boolean managed="xray".equals(h.optString("type"));
            String title=managed?"Xray · "+xrayEntry(h.optString("xrayId")).optString("name","Missing configuration"):h.optString("type","socks5")+" "+h.optString("host")+":"+h.optInt("port");
            Button edit=button((i+1)+". "+title,()->{if(managed)editXray(h.optString("xrayId"));else editHop(side,index);});
            row.addView(edit,new LinearLayout.LayoutParams(0,-2,1));
            row.addView(button("↑",()->{if(index>0){JSONArray source=hops(side),reordered=new JSONArray();for(int j=0;j<source.length();j++)reordered.put(source.get(j==index-1?index:j==index?index-1:j));current.put(side,reordered);store.save(profiles);refreshHops();rulesChanged();}}));
            row.addView(button("×",()->{JSONObject removed=hops(side).getJSONObject(index);store.putSecret(removed.optString("id"),"");hops(side).remove(index);store.save(profiles);refreshHops();rulesChanged();}));
            panel.addView(row);
            if("after".equals(side)){panel.addView(button("Apps · "+hopRuleSummary(h),()->editHopApps(h)));panel.addView(button("Domains · "+DomainRules.summary(h.optJSONObject("domainPolicy")),()->DomainRules.show(this,"Domains using this hop",h.optJSONObject("domainPolicy"),false,policy->{h.put("domainPolicy",policy);store.save(profiles);refreshHops();rulesChanged();})));}
        }
    }
    private String hopRuleSummary(JSONObject hop) {String mode=hop.optString("appFilterMode","all");JSONArray apps=hop.optJSONArray("appFilterApps");int count=apps==null?0:apps.length();return "include".equals(mode)?"Only selected ("+count+")":"exclude".equals(mode)?"Except selected ("+count+")":"All apps";}
    private void editHopApps(JSONObject hop) {
        LinearLayout box=new LinearLayout(this);box.setOrientation(1);box.setPadding(dp(20),dp(8),dp(20),dp(8));
        Spinner policy=new Spinner(this);policy.setAdapter(adapter(new String[]{"All apps","Only selected apps","All except selected apps"}));
        policy.setSelection("include".equals(hop.optString("appFilterMode"))?1:"exclude".equals(hop.optString("appFilterMode"))?2:0);box.addView(policy);
        java.util.LinkedHashSet<String> chosen=new java.util.LinkedHashSet<>();JSONArray apps=hop.optJSONArray("appFilterApps");if(apps!=null)for(int i=0;i<apps.length();i++)chosen.add(apps.optString(i));
        TextView summary=text(chosen.size()+" apps selected",13,false);box.addView(summary);
        box.addView(button("Choose apps",()->AppPicker.show(this,"Apps using this hop",chosen,true,result->{chosen.clear();chosen.addAll(result);summary.setText(chosen.size()+" apps selected");})));
        box.addView(text("VPN mode only. Apps skipping this hop still use the VPN and other matching After hops. Domain decisions take priority over app rules.",12,false));
        new AlertDialog.Builder(this).setTitle("Apps using this hop").setView(box).setNegativeButton("Cancel",null).setPositiveButton("Save",(d,w)->attempt(()->{JSONArray selected=new JSONArray();for(String name:chosen)selected.put(name);hop.put("appFilterMode",policy.getSelectedItemPosition()==1?"include":policy.getSelectedItemPosition()==2?"exclude":"all");hop.put("appFilterApps",selected);store.save(profiles);refreshHops();rulesChanged();})).show();
    }
    private void editHop(String side,int index) throws Exception {
        JSONObject existing=index>=0?hops(side).getJSONObject(index):new JSONObject().put("id",ProfileStore.id()).put("type","socks5").put("host","before".equals(side)?"127.0.0.1":"").put("port",1080);
        LinearLayout box=new LinearLayout(this);box.setOrientation(1);box.setPadding(dp(20),0,dp(20),0);
        Spinner type=new Spinner(this);type.setAdapter(adapter(new String[]{"socks5","http","https"}));type.setSelection("https".equals(existing.optString("type"))?2:"http".equals(existing.optString("type"))?1:0);box.addView(type);
        EditText host=InputFields.create(this),p=InputFields.create(this),u=InputFields.create(this),secret=InputFields.create(this); host.setHint("Host");host.setText(existing.optString("host"));p.setHint("Port");p.setInputType(InputType.TYPE_CLASS_NUMBER);p.setText(""+existing.optInt("port",1080));u.setHint("Username (optional)");u.setText(existing.optString("username"));secret.setHint("Password (optional)");secret.setInputType(InputType.TYPE_CLASS_TEXT|InputType.TYPE_TEXT_VARIATION_PASSWORD);secret.setText(existing.has("password")?existing.optString("password"):existing.optBoolean("rememberPassword")?readSecret(existing.optString("id")):"");box.addView(host);box.addView(p);box.addView(u);box.addView(secret);box.addView(text("Hop passwords are encrypted with Android Keystore when you save this profile.",12,false));
        EditText packageName=InputFields.create(this);
        packageName.setHint("Android local proxy app package");
        packageName.setText(existing.optString("androidPackage"));
        if("after".equals(side) || !mainVpn.isChecked()){
            box.addView(packageName);
            box.addView(button("Choose local proxy app",()->chooseProxyApp(packageName)));
        }
        AlertDialog dialog=new AlertDialog.Builder(this).setTitle(index<0?"Add proxy hop":"Edit proxy hop").setView(box).setNegativeButton("Cancel",null).setPositiveButton("Save",null).create();
        dialog.setOnShowListener(d->dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener(v->attempt(()->{if(host.getText().toString().trim().isEmpty())throw new Exception("Enter a proxy host.");JSONObject h=new JSONObject(existing.toString()).put("type",type.getSelectedItem().toString()).put("host",host.getText().toString().trim()).put("port",number(p)).put("username",u.getText().toString()).put("password",secret.getText().toString()).put("androidPackage",packageName.getText().toString().trim());if(index<0)hops(side).put(h);else hops(side).put(index,h);refreshHops();rulesChanged();dialog.dismiss();})));dialog.show();
    }
    private void chooseProxyApp(EditText field){java.util.LinkedHashSet<String> selected=new java.util.LinkedHashSet<>();if(field.length()>0)selected.add(field.getText().toString());AppPicker.show(this,"Local proxy app",selected,false,packages->{if(!packages.isEmpty())field.setText(packages.iterator().next());});}
    private void refreshAppSummary(){JSONArray apps=current.optJSONArray("appFilterApps");appFilterSummary.setText((apps==null?0:apps.length())+" apps selected");}
    private void chooseFilteredApps(){java.util.LinkedHashSet<String> selected=new java.util.LinkedHashSet<>();JSONArray apps=current.optJSONArray("appFilterApps");if(apps!=null)for(int i=0;i<apps.length();i++)selected.add(apps.optString(i));AppPicker.show(this,"VPN app selection",selected,true,packages->attempt(()->{JSONArray result=new JSONArray();for(String value:packages)result.put(value);current.put("appFilterApps",result);store.save(profiles);refreshAppSummary();rulesChanged();}));}
    private int enabledCount(String side){JSONArray a=current.optJSONArray(side);int count=0;if(a!=null)for(int i=0;i<a.length();i++)if(a.optJSONObject(i).optBoolean("enabled",true))count++;return count;}
    private void updateFlow(){
        if(current==null||flow==null)return;
        StringBuilder path=new StringBuilder(mode.getSelectedItemPosition()==1?"Device":"Apps");
        for(String side:new String[]{"before","after"}){
            JSONArray chain=current.optJSONArray(side);
            if(chain!=null)for(int i=0;i<chain.length();i++){JSONObject h=chain.optJSONObject(i);if(h.optBoolean("enabled",true)){String title="xray".equals(h.optString("type"))?xrayName(h.optString("xrayId")):h.optString("host")+":"+h.optInt("port");path.append(" → ").append(title);}}
            if("before".equals(side) && mainVpn.isChecked())path.append(" → VPN");
        }
        flow.setText(path.append(" → Destination").toString());
    }
    private String xrayName(String id){try{return xrayEntry(id).optString("name","Xray");}catch(Exception e){return "Missing Xray";}}

    private JSONObject hopPolicyWire(JSONObject source,JSONObject wire)throws Exception {return wire.put("domainPolicy",source.optJSONObject("domainPolicy")==null?new JSONObject():source.getJSONObject("domainPolicy")).put("appFilterMode",source.optString("appFilterMode","all")).put("appFilterApps",source.optJSONArray("appFilterApps")==null?new JSONArray():source.getJSONArray("appFilterApps"));}
    private JSONObject wireHop(JSONObject h)throws Exception{
        if("xray".equals(h.optString("type"))) {
            JSONObject entry=xrayEntry(h.optString("xrayId"));
            File file=xrayFile(entry);
            if(file==null || !file.isFile())throw new Exception("The selected Xray file is missing. Import it again.");
            File core=new File(getApplicationInfo().nativeLibraryDir,"libxray.so");
            if(!core.isFile())throw new Exception("This build is missing its Xray core.");
            return hopPolicyWire(h,new JSONObject().put("type","xray").put("xray",new JSONObject()
                .put("executable",core.getAbsolutePath()).put("configFile",file.getAbsolutePath()).put("outboundTag",entry.optString("outboundTag"))));
        }
        return hopPolicyWire(h,new JSONObject().put("type",h.optString("type","socks5")).put("host",h.getString("host")).put("port",h.getInt("port")).put("username",h.optString("username")).put("password",h.optBoolean("rememberPassword")?store.getSecret(h.getString("id")):"").put("androidPackage",h.optString("androidPackage")));
    }
    private void connect() throws Exception {connect(false);}
    private void connect(boolean approved) throws Exception {
        if(mode.getSelectedItemPosition()==1&&TunnelService.vpnProfile!=null&&!TunnelService.vpnProfile.equals(current.optString("id"))&&!approved){String choice=getSharedPreferences("appearance",0).getString("vpnConflict","refuse");if(choice.equals("refuse"))throw new Exception("Another profile uses VPN mode. Change VPN switching in Settings.");if(choice.equals("ask")){new AlertDialog.Builder(this).setTitle("Switch VPN connection?").setMessage("Disconnect the current VPN and connect this profile?").setNegativeButton("Keep current",null).setPositiveButton("Switch",(d,w)->attempt(()->connect(true))).show();return;}}

        if(profileRunning())return;if(libraryImporting)throw new Exception("Wait for the subscription import to finish.");saveCurrent();if(mainVpn.isChecked() && (current.optString("gateway").isEmpty()||current.optString("username").isEmpty()))throw new Exception("Enter a gateway and username.");if(mainVpn.isChecked() && password.getText().length()==0)throw new Exception("Enter your VPN password.");
        JSONObject config=new JSONObject().put("domainPolicy",current.optJSONObject("domainPolicy")==null?new JSONObject():current.getJSONObject("domainPolicy")).put("afterDomainPolicy",current.optJSONObject("afterDomainPolicy")==null?new JSONObject():current.getJSONObject("afterDomainPolicy")).put("directDns",current.optJSONArray("directDns")==null?new JSONArray():current.getJSONArray("directDns"));for(String key:new String[]{"gateway","port","username","realm","certificateSha256","mode","listenPort","dns","autoReconnect","androidDnsAfter","mainVpnEnabled"})config.put(key,current.get(key));config.put("profileId",current.getString("id")).put("profileName",current.optString("name")).put("vpnProxyEnabled",vpnProxy.isChecked()).put("afterFilterMode",current.optString("afterFilterMode","all")).put("afterFilterApps",current.optJSONArray("afterFilterApps")==null?new JSONArray():current.getJSONArray("afterFilterApps"));config.put("password",password.getText().toString()).put("tunName","Wayline");config.put("appFilterMode",current.optString("appFilterMode","all")).put("appFilterApps",current.optJSONArray("appFilterApps"));config.put("trustedCertificates",current.optJSONArray("trustedCertificates"));if(!sessionPin.isEmpty()){config.put("certificateSha256",sessionPin);sessionPin="";}
        for(String side:new String[]{"before","after"}){JSONArray result=new JSONArray(),a=hops(side);for(int i=0;i<a.length();i++)if(a.getJSONObject(i).optBoolean("enabled",true))result.put(wireHop(a.getJSONObject(i)).put("id",a.getJSONObject(i).optString("id")));config.put(side,result);}
        JSONArray bootstrap=new JSONArray(); ConnectivityManager cm=getSystemService(ConnectivityManager.class);LinkProperties lp=cm.getLinkProperties(cm.getActiveNetwork());if(lp!=null)for(InetAddress address:lp.getDnsServers())bootstrap.put(address.getHostAddress());config.put("bootstrapDns",bootstrap);
        config.put("replaceVpn",approved||getSharedPreferences("appearance",0).getString("vpnConflict","refuse").equals("switch"));config.put("requestToken",ConnectionIntent.shared.begin(config.getString("profileId")));awaitingConfig=config;
        if("vpn".equals(config.getString("mode"))){Intent permission=VpnService.prepare(this);if(permission!=null){startActivityForResult(permission,1);return;}}
        notificationThenStart();
    }
    private void notificationThenStart(){if(awaitingConfig==null||!ConnectionIntent.shared.allowed(awaitingConfig.optString("profileId"),awaitingConfig.optLong("requestToken")))return;if(Build.VERSION.SDK_INT>=33&&checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS)!=PackageManager.PERMISSION_GRANTED){requestPermissions(new String[]{Manifest.permission.POST_NOTIFICATIONS},4);return;}startConnection();}
    private void startConnection(){if(awaitingConfig==null||!ConnectionIntent.shared.allowed(awaitingConfig.optString("profileId"),awaitingConfig.optLong("requestToken"))){awaitingConfig=null;return;}String config=awaitingConfig.toString();awaitingConfig=null;startForegroundService(new Intent(this,TunnelService.class).putExtra("config",config));status.setText("Connecting");connect.setEnabled(false);disconnect.setEnabled(true);}
    @Override public void onRequestPermissionsResult(int request,String[] permissions,int[] results){super.onRequestPermissionsResult(request,permissions,results);if(request==4)startConnection();}
    private void stopProfile(String id){if(pendingRouting!=null)routingHandler.removeCallbacks(pendingRouting);pendingRouting=null;switchGeneration++;certificateRetryToken++;sessionPin="";if(awaitingConfig!=null&&id.equals(awaitingConfig.optString("profileId")))awaitingConfig=null;long token=ConnectionIntent.shared.stop(id);startService(new Intent(this,TunnelService.class).setAction(TunnelService.STOP).putExtra("profileId",id).putExtra("requestToken",token));}
    private Button liveTool(String title,Work work){Button value=button(title,work);value.setTag("live-view");return value;}
    private void showTrafficMonitor(){LinearLayout box=new LinearLayout(this);box.setOrientation(1);box.setPadding(dp(18),dp(12),dp(18),dp(12));box.setBackgroundColor(Color.parseColor(dark?"#101823":"#F1F5F8"));TextView heading=text("Application traffic",22,true);box.addView(heading);box.addView(text("Rows keep their positions · upload ↑ / download ↓",12,false));CheckBox enabled=new CheckBox(this);enabled.setText("Collect locally");enabled.setTextColor(ink);enabled.setChecked(TunnelService.monitorEnabled);box.addView(enabled);enabled.setOnCheckedChangeListener((v,checked)->{TunnelService.monitorEnabled=checked;getSharedPreferences("appearance",0).edit().putBoolean("monitorTraffic",checked).apply();});CheckBox pause=new CheckBox(this);pause.setText("Pause display");pause.setTextColor(ink);box.addView(pause);ScrollView scroll=new ScrollView(this);LinearLayout rows=new LinearLayout(this);rows.setOrientation(1);scroll.addView(rows);box.addView(scroll,new LinearLayout.LayoutParams(-1,0,1));TextView note=text("IP packets include headers and inner ACKs. Unknown/shared owners remain explicit. No traffic samples leave this device.",12,false);box.addView(note);java.util.Map<String,TextView> cards=new java.util.LinkedHashMap<>();Dialog dialog=new Dialog(this);dialog.setContentView(box);android.os.Handler handler=new android.os.Handler(getMainLooper());Runnable poll=new Runnable(){public void run(){if(!pause.isChecked()){java.util.Set<String> seen=new java.util.HashSet<>();for(int i=0;i<profiles.length();i++){JSONObject p=profiles.optJSONObject(i);String snapshot=TunnelService.trafficSnapshots.get(p.optString("id"));if(snapshot==null)continue;String[] groups=snapshot.split("\n\n");for(int j=1;j<groups.length;j++){String value=groups[j].trim();if(value.isEmpty())continue;String name=value.split("\n",2)[0];String key=p.optString("id")+"/"+name;seen.add(key);TextView card=cards.get(key);if(card==null){card=text("",14,false);card.setPadding(dp(16),dp(14),dp(16),dp(14));android.graphics.drawable.GradientDrawable surface=new android.graphics.drawable.GradientDrawable();surface.setColor(Color.parseColor(dark?"#1B2838":"#FFFFFF"));surface.setCornerRadius(dp(12));surface.setStroke(dp(1),Color.parseColor(dark?"#34465C":"#D2DEE8"));card.setBackground(surface);LinearLayout.LayoutParams lp=new LinearLayout.LayoutParams(-1,-2);lp.topMargin=dp(10);rows.addView(card,lp);cards.put(key,card);}card.setText(p.optString("name")+" · "+value);card.setAlpha(1f);}}for(java.util.Map.Entry<String,TextView> item:cards.entrySet())if(!seen.contains(item.getKey()))item.getValue().setAlpha(.45f);if(cards.isEmpty())note.setText(TunnelService.monitorEnabled?"Waiting for device-VPN app samples. Proxy-only mode has no app attribution.":"Monitoring paused.");}if(dialog.isShowing())handler.postDelayed(this,1000);}};Button close=button("Done",()->dialog.dismiss());box.addView(close);dialog.setOnDismissListener(v->handler.removeCallbacks(poll));dialog.show();dialog.getWindow().setLayout(-1,-1);poll.run();}
    private final android.os.Handler routingHandler=new android.os.Handler(android.os.Looper.getMainLooper());private Runnable pendingRouting;
    private void rulesChanged()throws Exception{if(loading||current==null)return;current.put("appFilterMode",appFilter.getSelectedItemPosition()==1?"include":appFilter.getSelectedItemPosition()==2?"exclude":"all").put("afterFilterMode",afterFilter.getSelectedItemPosition()==1?"include":afterFilter.getSelectedItemPosition()==2?"exclude":"all");for(String side:new String[]{"before","after"}){JSONArray list=hops(side);for(int i=0;i<list.length();i++){JSONObject h=list.getJSONObject(i);if(h.has("password")){String secret=h.optString("password");store.putSecret(h.optString("id"),secret);h.put("rememberPassword",!secret.isEmpty());h.remove("password");}}}store.save(profiles);if(!profileRunning())return;String id=current.optString("id");if(pendingRouting!=null)routingHandler.removeCallbacks(pendingRouting);pendingRouting=()->attempt(()->{pendingRouting=null;if(current==null||!id.equals(current.optString("id"))||!profileRunning())return;JSONObject patch=new JSONObject(current.toString()).put("profileId",id);for(String side:new String[]{"before","after"}){JSONArray wire=new JSONArray(),original=hops(side);for(int i=0;i<original.length();i++)if(original.getJSONObject(i).optBoolean("enabled",true))wire.put(wireHop(original.getJSONObject(i)).put("id",original.getJSONObject(i).optString("id")));patch.put(side,wire);}startService(new Intent(this,TunnelService.class).putExtra("routingUpdate",patch.toString()));});routingHandler.postDelayed(pendingRouting,650);}
    private boolean recordingShortcuts;
    private void showShortcutSettings(){recordingShortcuts=true;String[] actions={"Connect","Disconnect","Monitor","Logs"};LinearLayout box=new LinearLayout(this);box.setOrientation(1);box.setPadding(dp(20),dp(14),dp(20),dp(14));box.setBackgroundColor(Color.parseColor(dark?"#101823":"#F1F5F8"));box.addView(text("Keyboard shortcuts",22,true));TextView note=text("Keyboard shortcuts work while Wayline is focused. Android does not allow arbitrary global key registration. For system-wide quick Disconnect, add the Disconnect Wayline tile from Quick Settings editing, or use the VPN notification.",13,false);box.addView(note);java.util.ArrayList<EditText> fields=new java.util.ArrayList<>();String[] defaults={"Ctrl+Shift+C","Ctrl+Shift+D","Ctrl+Shift+M","Ctrl+Shift+L"};for(int i=0;i<actions.length;i++){LinearLayout card=new LinearLayout(this);card.setOrientation(1);card.setPadding(dp(16),dp(12),dp(16),dp(12));android.graphics.drawable.GradientDrawable surface=new android.graphics.drawable.GradientDrawable();surface.setColor(Color.parseColor(dark?"#1B2838":"#FFFFFF"));surface.setCornerRadius(dp(12));card.setBackground(surface);LinearLayout.LayoutParams lp=new LinearLayout.LayoutParams(-1,-2);lp.topMargin=dp(12);box.addView(card,lp);card.addView(text(actions[i]+" · App only",15,true));EditText field=InputFields.create(this);field.setSingleLine(true);field.setText(getSharedPreferences("appearance",0).getString("shortcut"+actions[i],defaults[i]));field.setTextColor(ink);field.setTypeface(android.graphics.Typeface.MONOSPACE);field.setHint("Ctrl+Shift+D · blank to disable");card.addView(field);fields.add(field);field.setOnKeyListener((v,keyCode,event)->{if(event.getAction()==android.view.KeyEvent.ACTION_DOWN&&(event.isCtrlPressed()||event.isAltPressed())&&keyCode!=android.view.KeyEvent.KEYCODE_CTRL_LEFT&&keyCode!=android.view.KeyEvent.KEYCODE_CTRL_RIGHT&&keyCode!=android.view.KeyEvent.KEYCODE_ALT_LEFT&&keyCode!=android.view.KeyEvent.KEYCODE_ALT_RIGHT&&keyCode!=android.view.KeyEvent.KEYCODE_SHIFT_LEFT&&keyCode!=android.view.KeyEvent.KEYCODE_SHIFT_RIGHT){String key=android.view.KeyEvent.keyCodeToString(keyCode).replace("KEYCODE_","");String value=(event.isCtrlPressed()?"Ctrl+":"")+(event.isAltPressed()?"Alt+":"")+(event.isShiftPressed()?"Shift+":"")+key;try{field.setText(ShortcutGesture.normalize(value));}catch(Exception ignored){}return true;}return false;});}ScrollView shortcutsScroll=new ScrollView(this);shortcutsScroll.addView(box);AlertDialog dialog=new AlertDialog.Builder(this).setTitle("Shortcuts and quick actions").setView(shortcutsScroll).setNegativeButton("Cancel",null).setPositiveButton("Save",null).create();dialog.setOnShowListener(v->dialog.getButton(-1).setOnClickListener(w->{try{java.util.Set<String> used=new java.util.HashSet<>();for(EditText field:fields){String value=ShortcutGesture.normalize(field.getText().toString());if(!value.isEmpty()&&!used.add(value))throw new Exception("Each shortcut must be unique.");}android.content.SharedPreferences.Editor prefs=getSharedPreferences("appearance",0).edit();for(int i=0;i<actions.length;i++)prefs.putString("shortcut"+actions[i],ShortcutGesture.normalize(fields.get(i).getText().toString()));prefs.apply();dialog.dismiss();}catch(Exception error){new AlertDialog.Builder(this).setMessage(error.getMessage()).setPositiveButton("OK",null).show();}}));dialog.setOnDismissListener(v->recordingShortcuts=false);dialog.show();}
    @Override public boolean onKeyShortcut(int keyCode,android.view.KeyEvent event){if(recordingShortcuts)return super.onKeyShortcut(keyCode,event);String key=android.view.KeyEvent.keyCodeToString(keyCode).replace("KEYCODE_","");String gesture=(event.isCtrlPressed()?"CTRL+":"")+(event.isAltPressed()?"ALT+":"")+(event.isShiftPressed()?"SHIFT+":"")+key;String[] actions={"Connect","Disconnect","Monitor","Logs"},defaults={"Ctrl+Shift+C","Ctrl+Shift+D","Ctrl+Shift+M","Ctrl+Shift+L"};for(int i=0;i<actions.length;i++)if(gesture.equalsIgnoreCase(getSharedPreferences("appearance",0).getString("shortcut"+actions[i],defaults[i]))){final int action=i;attempt(()->{if(action==0)connect();else if(action==1)stopServiceSession();else if(action==2)showTrafficMonitor();else{refreshLog();selectPage("Logs");}});return true;}return super.onKeyShortcut(keyCode,event);}
    private void stopServiceSession(){if(current!=null)stopProfile(current.optString("id"));}
    private void refreshStatus(){if(status==null)return;status.setText(current==null?"Disconnected":TunnelService.statuses.getOrDefault(current.optString("id"),"Disconnected")+" | proxy "+TunnelService.proxyPorts.getOrDefault(current.optString("id"),0));boolean pending=current!=null&&ConnectionIntent.shared.pending(current.optString("id"));connect.setEnabled(!profileRunning()&&!pending&&!libraryImporting);disconnect.setEnabled(profileRunning()||pending);enable(connectionPage,true);lockConnection(connectionPage,profileRunning());profilePicker.setEnabled(true);enable(chainPage,true);if(mainHop!=null)mainHop.setEnabled(!profileRunning());enable(xraysPage,true);if(profileRunning()){for(int n=1;n<xrayList.getChildCount();n++)enable(xrayList.getChildAt(n),false);}}
    private void lockConnection(View view,boolean active){if(view instanceof EditText || view instanceof Spinner&&view!=appFilter&&view!=afterFilter || view instanceof CheckBox || view instanceof Button && !"live-view".equals(view.getTag())&&!"routing-ui".equals(view.getTag()))view.setEnabled(!active);if(view instanceof ViewGroup)for(int i=0;i<((ViewGroup)view).getChildCount();i++)lockConnection(((ViewGroup)view).getChildAt(i),active);}
    private void enable(View view,boolean value){view.setEnabled(value);if(view instanceof ViewGroup)for(int i=0;i<((ViewGroup)view).getChildCount();i++)enable(((ViewGroup)view).getChildAt(i),value);}
    private void refreshLog(){if(log==null)return;StringBuilder b=new StringBuilder();synchronized(TunnelService.history){for(String line:TunnelService.history)b.append(line).append('\n');}log.setText(b.toString());}
    private void importProfile(){Intent intent=new Intent(Intent.ACTION_OPEN_DOCUMENT).setType("application/json").addCategory(Intent.CATEGORY_OPENABLE);startActivityForResult(intent,2);}
    private File xrayFile(JSONObject profile) {
        String id=profile.optString("xrayConfigId");
        return id.matches("[0-9a-f-]{36}") ? new File(getFilesDir(),"xray-"+id+".json") : null;
    }
    private void showXray() {
        attempt(()->renderXrays());
        updateFlow();
    }
    private JSONArray xrays() throws Exception {
        JSONArray list=current.optJSONArray("xrays");
        if(list==null) {
            list=new JSONArray();
            String legacy=current.optString("xrayConfigId");
            if(!legacy.isEmpty()) {
                list.put(new JSONObject().put("id",legacy).put("xrayConfigId",legacy).put("name","Imported Xray").put("outboundTag",current.optString("xrayOutboundTag")));
                hops("after").put(new JSONObject().put("id",ProfileStore.id()).put("type","xray").put("xrayId",legacy).put("enabled",true));
                current.remove("xrayConfigId");current.remove("xrayOutboundTag");
            }
            current.put("xrays",list);
        }
        return list;
    }
    private JSONObject xrayEntry(String id)throws Exception{
        JSONArray list=xrays();
        for(int i=0;i<list.length();i++)if(id.equals(list.getJSONObject(i).optString("id")))return list.getJSONObject(i);
        throw new Exception("Saved Xray configuration is missing.");
    }
    private boolean xrayEnabled(String id)throws Exception{
        for(String side:new String[]{"before","after"}){
            JSONArray list=hops(side);
            for(int i=0;i<list.length();i++)if(id.equals(list.getJSONObject(i).optString("xrayId")) && list.getJSONObject(i).optBoolean("enabled",true))return true;
        }
        return false;
    }
    private void renderXrays()throws Exception{
        if(xrayList==null)return;renderSubscriptionTabs();xrayList.removeAllViews();JSONArray all=xrays(),list=new JSONArray();int activeCount=0;for(int n=0;n<all.length();n++){JSONObject item=all.getJSONObject(n);if(selectedSubscription.equals("*")||selectedSubscription.equals(item.optString("subscriptionId")))list.put(item);if(xrayEnabled(item.optString("id")))activeCount++;}xrayPage=Math.max(0,Math.min(xrayPage,Math.max(0,(list.length()-1)/24)));final int nodeCount=list.length();LinearLayout paging=row();paging.addView(button("‹",()->{xrayPage=Math.max(0,xrayPage-1);renderXrays();}),weighted());paging.addView(text("Page "+(xrayPage+1)+" / "+Math.max(1,(list.length()+23)/24),13,false),weighted());paging.addView(button("›",()->{if((xrayPage+1)*24<nodeCount)xrayPage++;renderXrays();}),weighted());xrayList.addView(paging);
        for(int i=xrayPage*24;i<Math.min(list.length(),(xrayPage+1)*24);i++){
            JSONObject entry=list.getJSONObject(i);if(!selectedSubscription.equals("*") && !selectedSubscription.equals(entry.optString("subscriptionId")))continue;String id=entry.getString("id");boolean active=xrayEnabled(id);
            LinearLayout card=new LinearLayout(this);card.setOrientation(1);card.setPadding(dp(14),dp(12),dp(14),dp(12));GradientDrawable bg=new GradientDrawable();bg.setColor(Color.parseColor(dark?"#172332":"#FFFFFF"));bg.setCornerRadius(dp(16));bg.setStroke(dp(1),Color.parseColor(dark?"#304254":"#D5DFE8"));card.setBackground(bg);
            LinearLayout top=row();CheckBox toggle=new CheckBox(this);toggle.setText(entry.optString("name","Xray"));toggle.setTextSize(17);toggle.setTypeface(null,Typeface.BOLD);toggle.setChecked(active);top.addView(toggle,new LinearLayout.LayoutParams(-1,-2));card.addView(top);
            StringBuilder positions=new StringBuilder();for(String side:new String[]{"before","after"}){JSONArray chain=hops(side);for(int j=0;j<chain.length();j++){JSONObject hop=chain.getJSONObject(j);if(id.equals(hop.optString("xrayId")))positions.append(side.equals("before")?"Entry #":"Exit #").append(j+1).append(hop.optBoolean("enabled",true)?" · On   ":" · Off   ");}}
            card.addView(text(positions.length()==0?"Saved · not in chain":positions.toString(),12,false));

            toggle.setOnCheckedChangeListener((v,checked)->attempt(()->{boolean found=false;for(String side:new String[]{"before","after"}){JSONArray chain=hops(side);for(int j=0;j<chain.length();j++)if(id.equals(chain.getJSONObject(j).optString("xrayId"))){chain.getJSONObject(j).put("enabled",checked);found=true;}}if(checked&&!found)addXrayHop(id,"after");store.save(profiles);refreshHops();rulesChanged();renderXrays();}));
            LinearLayout actions=row();actions.addView(button("Settings",()->editXray(id)),weighted());actions.addView(button("Add hop",()->new AlertDialog.Builder(this).setTitle("Place "+entry.optString("name")).setItems(new String[]{"Before VPN · entry","After VPN · exit"},(d,n)->attempt(()->{addXrayHop(id,n==0?"before":"after");store.save(profiles);refreshHops();rulesChanged();renderXrays();})).show()),weighted());actions.addView(button("Delete",()->deleteXray(id)),weighted());card.addView(actions);
            LinearLayout.LayoutParams layout=new LinearLayout.LayoutParams(-1,-2);layout.setMargins(0,dp(6),0,dp(10));xrayList.addView(card,layout);
        }
        xrayStatus.setText(all.length()+" saved · "+activeCount+" enabled");if(xrayList.getChildCount()==0)xrayList.addView(text("No nodes in this tab. Import a subscription or choose another tab.",14,false));if(profileRunning()){for(int n=1;n<xrayList.getChildCount();n++)enable(xrayList.getChildAt(n),false);}
    }
    private String subscriptionTabSignature="";
    private void renderSubscriptionTabs()throws Exception{
        JSONArray groups=current.optJSONArray("subscriptions");String signature=current.optString("id")+"|"+selectedSubscription+"|"+(groups==null?"":groups.toString());if(signature.equals(subscriptionTabSignature))return;subscriptionTabSignature=signature;
        subscriptionTabs.removeAllViews();addSubscriptionTab("*","All");addSubscriptionTab("","Manual");if(groups!=null)for(int i=0;i<groups.length();i++){JSONObject group=groups.getJSONObject(i);String label=group.optString("name");if(label.isEmpty()||label.equals("Subscription"))label="Subscription "+(i+1);addSubscriptionTab(group.getString("id"),label);}
    }
    private void addSubscriptionTab(String id,String title){Button tab=button(title,()->{selectedSubscription=id;xrayPage=0;renderXrays();});tab.setSelected(id.equals(selectedSubscription));subscriptionTabs.addView(tab);}
    private void addXrayHop(String id,String side)throws Exception{
        hops(side).put(new JSONObject().put("id",ProfileStore.id()).put("type","xray").put("xrayId",id).put("enabled",true));
    }
    private JSONObject readXray(JSONObject entry)throws Exception{return new JSONObject(new String(java.nio.file.Files.readAllBytes(xrayFile(entry).toPath()),StandardCharsets.UTF_8));}
    private JSONObject selectedOutbound(JSONObject config,String tag)throws Exception{JSONArray outs=config.getJSONArray("outbounds");for(int i=0;i<outs.length();i++){JSONObject out=outs.getJSONObject(i);if(!tag.isEmpty()?tag.equals(out.optString("tag")):!"freedom".equals(out.optString("protocol"))&&!"blackhole".equals(out.optString("protocol")))return out;}throw new Exception("Select an outbound tag.");}
    private JSONObject xrayServer(JSONObject out)throws Exception{JSONObject settings=out.getJSONObject("settings");JSONArray servers=settings.optJSONArray("vnext");if(servers==null)servers=settings.getJSONArray("servers");return servers.getJSONObject(0);}
    private EditText setting(LinearLayout panel,String title,String value,boolean secret){panel.addView(label(title));EditText field=InputFields.create(this);field.setText(value);field.setTextSize(14);field.setSingleLine(true);if(secret)field.setInputType(129);panel.addView(field);return field;}
    private void editXray(String id)throws Exception{
        if(profileRunning())return;JSONObject entry=xrayEntry(id),config=readXray(entry),out=selectedOutbound(config,entry.optString("outboundTag")),server=xrayServer(out);
        ScrollView scroll=new ScrollView(this);LinearLayout panel=new LinearLayout(this);panel.setOrientation(1);panel.setPadding(dp(20),0,dp(20),dp(12));scroll.addView(panel);
        EditText title=setting(panel,"Configuration name",entry.optString("name"),false),address=setting(panel,"Server",server.optString("address"),false),serverPort=setting(panel,"Port",String.valueOf(server.optInt("port")),false);
        JSONObject account=server;JSONArray users=server.optJSONArray("users");if(users!=null&&users.length()>0)account=users.getJSONObject(0);final JSONObject credentials=account;String credentialKey=account.has("id")?"id":"password";
        EditText credential=setting(panel,"id".equals(credentialKey)?"User ID":"Password",account.optString(credentialKey),true),tag=setting(panel,"Outbound tag",out.optString("tag"),false);
        panel.addView(text("Protocol: "+out.optString("protocol")+". Open JSON settings for transport, TLS, Reality and other protocol options.",12,false));
        final AlertDialog[] holder=new AlertDialog[1];panel.addView(button("Edit all JSON settings",()->{holder[0].dismiss();editXrayJson(entry,config); }));
        AlertDialog dialog=new AlertDialog.Builder(this).setTitle("Xray settings").setView(scroll).setNegativeButton("Cancel",null).setPositiveButton("Save settings",null).create();dialog.setOnShowListener(d->dialog.getButton(-1).setOnClickListener(v->attempt(()->{
            int n=Integer.parseInt(serverPort.getText().toString());if(address.getText().toString().trim().isEmpty()||n<1||n>65535||title.getText().toString().trim().isEmpty())throw new Exception("Enter a name, server and valid port.");
            server.put("address",address.getText().toString().trim()).put("port",n);if(credentials.has(credentialKey)||credential.getText().length()>0)credentials.put(credentialKey,credential.getText().toString());out.put("tag",tag.getText().toString().trim());config.put("remarks",title.getText().toString().trim());writeXray(entry,config);entry.put("name",title.getText().toString().trim()).put("outboundTag",tag.getText().toString().trim());store.save(profiles);renderXrays();refreshHops();rulesChanged();dialog.dismiss();
        })));holder[0]=dialog;dialog.show();
    }
    private void writeXray(JSONObject entry,JSONObject config)throws Exception{File file=xrayFile(entry),temp=new File(file.getPath()+".tmp");try(FileOutputStream stream=new FileOutputStream(temp)){stream.write(config.toString(2).getBytes(StandardCharsets.UTF_8));stream.getFD().sync();}java.nio.file.Files.move(temp.toPath(),file.toPath(),java.nio.file.StandardCopyOption.REPLACE_EXISTING);}
    private void editXrayJson(JSONObject entry,JSONObject config)throws Exception{
        EditText json=InputFields.create(this);json.setText(config.toString(2));json.setTypeface(Typeface.MONOSPACE);json.setTextSize(12);json.setMinLines(8);json.setMaxLines(16);json.setGravity(android.view.Gravity.TOP);
        AlertDialog dialog=new AlertDialog.Builder(this).setTitle("JSON settings · "+entry.optString("name")).setView(json).setNegativeButton("Cancel",null).setPositiveButton("Save JSON",null).create();dialog.setOnShowListener(d->dialog.getButton(-1).setOnClickListener(v->attempt(()->{JSONObject updated=new JSONObject(json.getText().toString());selectedOutbound(updated,entry.optString("outboundTag"));writeXray(entry,updated);renderXrays();dialog.dismiss();})));dialog.show();
    }
    private void deleteXray(String id)throws Exception{
        JSONObject entry=xrayEntry(id);
        new AlertDialog.Builder(this).setTitle("Delete saved Xray?").setMessage("Remove this configuration and its chain hops?").setNegativeButton("Cancel",null).setPositiveButton("Delete",(d,w)->attempt(()->{
            JSONArray list=xrays();for(int i=list.length()-1;i>=0;i--)if(id.equals(list.getJSONObject(i).optString("id")))list.remove(i);
            for(String side:new String[]{"before","after"}){JSONArray chain=hops(side);for(int i=chain.length()-1;i>=0;i--)if(id.equals(chain.getJSONObject(i).optString("xrayId")))chain.remove(i);}
            store.save(profiles);File file=xrayFile(entry);if(file!=null)file.delete();renderXrays();refreshHops();
        })).show();
    }
    private void pickXray() throws Exception {
        xrayTarget=current.getString("id");
        Intent intent=new Intent(Intent.ACTION_OPEN_DOCUMENT).setType("*/*").addCategory(Intent.CATEGORY_OPENABLE);
        startActivityForResult(intent,PICK_XRAY);
    }
    private void importXray(Uri uri, String target) throws Exception {
        if(target==null || !target.equals(current.optString("id")))
            throw new Exception("Select the original profile and import the Xray JSON again.");
        ByteArrayOutputStream bytes=new ByteArrayOutputStream();
        try(InputStream in=getContentResolver().openInputStream(uri)) {
            if(in==null) throw new Exception("Could not open the Xray JSON.");
            byte[] buffer=new byte[4096];
            int count;
            while((count=in.read(buffer))!=-1) {
                if(bytes.size()+count>1024*1024) throw new Exception("Xray JSON exceeds 1 MiB.");
                bytes.write(buffer,0,count);
            }
        }
        importName="";importXrayText(bytes.toString("UTF-8"),target);
    }
    private void pasteXray() throws Exception {
        ClipboardManager clipboard=getSystemService(ClipboardManager.class);
        if(!clipboard.hasPrimaryClip() || clipboard.getPrimaryClip().getItemCount()==0)
            throw new Exception("Copy Xray JSON or a share link first.");
        CharSequence text=clipboard.getPrimaryClip().getItemAt(0).coerceToText(this);
        importXrayText(text==null?"":text.toString(),current.getString("id"));
    }
    private void enterXray() {
        EditText text=InputFields.create(this);
        text.setHint("vmess://, vless://, trojan://, ss:// or Xray JSON");
        text.setMinLines(3);text.setMaxLines(8);
        AlertDialog dialog=new AlertDialog.Builder(this).setTitle("Import Xray")
            .setView(text).setNegativeButton("Cancel",null).setPositiveButton("Import",null).create();
        dialog.setOnShowListener(d->dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener(v->attempt(()->{
            importXrayText(text.getText().toString(),current.getString("id"));dialog.dismiss();
        })));
        dialog.show();
    }
    private void importXrayText(String text,String target) throws Exception {
        if(text.trim().startsWith("https://") || text.contains("\n") && !text.trim().startsWith("{")){importLibrary(text,target);return;}
        if(text.isEmpty() || text.getBytes(StandardCharsets.UTF_8).length>1024*1024)
            throw new Exception("Enter Xray JSON or a share link up to 1 MiB.");
        importName=guessXrayName(text);xrayStatus.setText("Importing Xray…");
        new Thread(()->{
            try {
                File engine=new File(getApplicationInfo().nativeLibraryDir,"libwayline.so");
                java.lang.Process child=new ProcessBuilder(engine.getAbsolutePath(),"--import-xray").start();
                FutureTask<byte[]> output=new FutureTask<>(()->{
                    try(InputStream in=child.getInputStream();ByteArrayOutputStream bytes=new ByteArrayOutputStream()){
                        byte[] block=new byte[4096];int n;
                        while((n=in.read(block))!=-1){
                            if(bytes.size()+n>1024*1024)throw new Exception("Imported config exceeds 1 MiB.");
                            bytes.write(block,0,n);
                        }
                        return bytes.toByteArray();
                    }
                });
                new Thread(output,"Wayline-import-output").start();
                byte[] canonical;
                try {
                    try(OutputStream input=child.getOutputStream()){input.write(text.getBytes(StandardCharsets.UTF_8));}
                    if(!child.waitFor(10,TimeUnit.SECONDS) || child.exitValue()!=0)
                        throw new Exception("Choose Xray JSON or a supported vmess://, vless://, trojan:// or ss:// link. TLS verification must be enabled.");
                    canonical=output.get(2,TimeUnit.SECONDS);
                } finally { child.destroy(); }
                runOnUiThread(()->attempt(()->storeXray(canonical,target)));
            } catch(Exception failure){
                runOnUiThread(()->{showXray();error(failure.getMessage());});
            }
        },"Wayline-Xray-import").start();
    }
    private void storeXray(byte[] canonical,String target) throws Exception {
        if(!target.equals(current.optString("id")))
            throw new Exception("Select the original profile and import again.");
        String id=ProfileStore.id();
        File imported=new File(getFilesDir(),"xray-"+id+".json");
        try {
            try(FileOutputStream out=new FileOutputStream(imported)) {
                out.write(canonical);
                out.getFD().sync();
            }
            JSONArray list=xrays();
            list.put(new JSONObject().put("id",id).put("xrayConfigId",id).put("name",new JSONObject(new String(canonical,StandardCharsets.UTF_8)).optString("remarks",importName).trim().isEmpty()?"Xray "+(list.length()+1):new JSONObject(new String(canonical,StandardCharsets.UTF_8)).optString("remarks",importName)).put("outboundTag",""));
            if(!profileRunning())addXrayHop(id,"after");
            store.save(profiles);
        } catch(Exception failure) {
            JSONArray entries=xrays();
            for(int i=entries.length()-1;i>=0;i--)if(id.equals(entries.getJSONObject(i).optString("id")))entries.remove(i);
            for(String side:new String[]{"before","after"}){
                JSONArray chain=hops(side);
                for(int i=chain.length()-1;i>=0;i--)if(id.equals(chain.getJSONObject(i).optString("xrayId")))chain.remove(i);
            }
            imported.delete();
            throw failure;
        }
        showXray();refreshHops();
    }
    private void clearXray() throws Exception {
        if(profileRunning())return;
        for(String side:new String[]{"before","after"}){
            JSONArray chain=hops(side);
            for(int i=0;i<chain.length();i++)if("xray".equals(chain.getJSONObject(i).optString("type")))chain.getJSONObject(i).put("enabled",false);
        }
        store.save(profiles);renderXrays();refreshHops();
    }
    private void switchProfile(){String[] names=new String[profiles.length()];for(int i=0;i<names.length;i++)names[i]=profiles.optJSONObject(i).optString("name");new AlertDialog.Builder(this).setTitle("Connect profile").setItems(names,(d,index)->attempt(()->{if(!profileRunning())saveCurrent();refreshPicker(index);if(!profileRunning())connect();})).setNegativeButton("Cancel",null).show();}
    private void showSessions(){String[] ids=TunnelService.statuses.keySet().toArray(new String[0]);String[] labels=new String[ids.length];for(int i=0;i<ids.length;i++){String title="Profile";for(int j=0;j<profiles.length();j++)if(ids[i].equals(profiles.optJSONObject(j).optString("id")))title=profiles.optJSONObject(j).optString("name");labels[i]=title+" | proxy "+TunnelService.proxyPorts.getOrDefault(ids[i],0)+" | tap to disconnect";}new AlertDialog.Builder(this).setTitle("Active connections").setItems(labels,(d,index)->stopProfile(ids[index])).setNegativeButton("Done",null).show();}
    private void switchWhenStopped(int index,int tries,int generation){if(generation!=switchGeneration)return;if(profileRunning()){if(tries>=150){error("Disconnect is taking too long. Try again after it stops.");return;}new android.os.Handler(getMainLooper()).postDelayed(()->switchWhenStopped(index,tries+1,generation),100);return;}attempt(()->{refreshPicker(index);connect();});}
    private void duplicateCombination()throws Exception {
        saveCurrent();JSONObject original=current,copy=new JSONObject(current.toString());
        copy.put("id",ProfileStore.id()).put("name",original.optString("name")+" copy");
        if(copy.optBoolean("rememberPassword"))store.putSecret(copy.getString("id"),password.getText().toString());
        for(String side:new String[]{"before","after"}){JSONArray a=copy.optJSONArray(side);if(a!=null)for(int i=0;i<a.length();i++){JSONObject hop=a.getJSONObject(i);String old=hop.optString("id");hop.put("id",ProfileStore.id());if(hop.optBoolean("rememberPassword"))store.putSecret(hop.getString("id"),store.getSecret(old));}}
        JSONArray library=copy.optJSONArray("xrays");
        if(library!=null)for(int i=0;i<library.length();i++){JSONObject entry=library.getJSONObject(i);File source=xrayFile(entry);String id=ProfileStore.id();File dest=new File(getFilesDir(),"xray-"+id+".json");try(InputStream in=new java.io.FileInputStream(source);OutputStream out=new FileOutputStream(dest)){byte[] block=new byte[8192];int n;while((n=in.read(block))!=-1)out.write(block,0,n);}entry.put("xrayConfigId",id);}
        profiles.put(copy);store.save(profiles);refreshPicker(profiles.length()-1);
    }
    private void enterLibrary(){
        EditText field=InputFields.create(this);field.setHint("HTTPS subscription URL, Base64 or share-link list");field.setMinLines(3);
        new AlertDialog.Builder(this).setTitle("Import subscription / node list").setView(field).setNegativeButton("Cancel",null).setPositiveButton("Import",(d,w)->attempt(()->importLibrary(field.getText().toString(),current.getString("id")))).show();
    }
    private void refreshSubscriptions()throws Exception {
        JSONArray subscriptions=current.optJSONArray("subscriptions");if(subscriptions==null||subscriptions.length()==0)throw new Exception("Add a subscription URL first.");
        // Imports are serialized so profile saves and node deduplication stay atomic.
        ArrayList<String> urls=new ArrayList<>();for(int i=0;i<subscriptions.length();i++)if(selectedSubscription.equals("*") || selectedSubscription.equals(subscriptions.getJSONObject(i).optString("id")))urls.add(subscriptions.getJSONObject(i).getString("url"));
        refreshLibraryQueue(urls,0,current.getString("id"));
    }
    private void refreshLibraryQueue(ArrayList<String> urls,int index,String target)throws Exception {if(index<urls.size())importLibrary(urls.get(index),target,()->attempt(()->refreshLibraryQueue(urls,index+1,target)));}
    private void importLibrary(String text,String target)throws Exception {importLibrary(text,target,null);}
    private void importLibrary(String text,String target,Runnable next)throws Exception {
        if(libraryImporting)throw new Exception("Wait for the current import to finish.");
        String value=text.trim();boolean remote=value.startsWith("https://");
        if(value.isEmpty() || value.getBytes(StandardCharsets.UTF_8).length>3*1024*1024)throw new Exception("Enter a subscription URL or node list up to 3 MiB.");
        JSONObject librarySnapshot=new JSONObject(current.toString());
        String downloadProxy=profileRunning() && !directDownload.isChecked()?"socks5://127.0.0.1:"+TunnelService.ports.getOrDefault(current.optString("id"),current.optInt("listenPort",1080)):"";
        libraryImporting=true;xrayStatus.setText("Importing subscription / node list…");
        new Thread(()->{
            try {
                java.lang.Process child=new ProcessBuilder(new File(getApplicationInfo().nativeLibraryDir,"libwayline.so").getAbsolutePath(),"--import-library").start();
                FutureTask<String> output=new FutureTask<>(()->readLibraryStream(child.getInputStream(),4*1024*1024));
                FutureTask<String> errors=new FutureTask<>(()->readLibraryStream(child.getErrorStream(),8192));new Thread(output).start();new Thread(errors).start();
                String result;
                try{try(OutputStream input=child.getOutputStream()){input.write(new JSONObject().put("text",remote?"":value).put("url",remote?value:"").put("proxy",downloadProxy).toString().getBytes(StandardCharsets.UTF_8));}
                    if(!child.waitFor(35,TimeUnit.SECONDS))throw new Exception("Subscription import timed out.");if(child.exitValue()!=0)throw new Exception(errors.get(2,TimeUnit.SECONDS).trim());result=output.get(2,TimeUnit.SECONDS);
                }finally{child.destroy();}
                JSONObject prepared=new JSONObject(result);JSONArray incoming=prepared.getJSONArray("nodes");java.util.HashSet<String> existingKeys=new java.util.HashSet<>();String sourceId="";JSONArray sourceGroups=librarySnapshot.optJSONArray("subscriptions");if(remote&&sourceGroups!=null)for(int n=0;n<sourceGroups.length();n++)if(value.equals(sourceGroups.getJSONObject(n).optString("url")))sourceId=sourceGroups.getJSONObject(n).optString("id");JSONArray snapshotNodes=librarySnapshot.optJSONArray("xrays");if(snapshotNodes!=null&&(!remote||!sourceId.isEmpty()))for(int n=0;n<snapshotNodes.length();n++){JSONObject node=snapshotNodes.getJSONObject(n);if(sourceId.equals(node.optString("subscriptionId")))existingKeys.add(node.optString("remoteKey"));}
                java.util.HashMap<String,String> preparedIds=new java.util.HashMap<>();for(int n=0;n<incoming.length();n++){JSONObject node=incoming.getJSONObject(n);String key=node.getString("key");if(existingKeys.contains(key))continue;String id=ProfileStore.id();try(FileOutputStream file=new FileOutputStream(new File(getFilesDir(),"xray-"+id+".json"))){file.write(node.getJSONObject("config").toString().getBytes(StandardCharsets.UTF_8));}preparedIds.put(key,id);}
                runOnUiThread(()->{libraryImporting=false;attempt(()->{
                    if(!target.equals(current.optString("id"))){for(String id:preparedIds.values())new File(getFilesDir(),"xray-"+id+".json").delete();throw new Exception("Select the original profile and import again.");}
                    JSONObject parsed=new JSONObject(result);JSONArray subscriptions=current.optJSONArray("subscriptions");if(subscriptions==null){subscriptions=new JSONArray();current.put("subscriptions",subscriptions);}JSONObject subscription=null;
                    if(remote){for(int i=0;i<subscriptions.length();i++)if(value.equals(subscriptions.getJSONObject(i).optString("url")))subscription=subscriptions.getJSONObject(i);if(subscription==null){String label=Uri.parse(value).getFragment();subscription=new JSONObject().put("id",ProfileStore.id()).put("url",value).put("name",label==null?"Subscription":label);subscriptions.put(subscription);}subscription.put("updatedAt",System.currentTimeMillis());}
                    String subId=subscription==null?"":subscription.getString("id");JSONArray nodes=parsed.getJSONArray("nodes"),library=xrays();int added=0;
                    for(int i=0;i<nodes.length();i++){JSONObject node=nodes.getJSONObject(i);boolean found=false;for(int j=0;j<library.length();j++){JSONObject item=library.getJSONObject(j);if(subId.equals(item.optString("subscriptionId"))&&node.getString("key").equals(item.optString("remoteKey"))){found=true;break;}}if(found)continue;
                        String id=preparedIds.get(node.getString("key"));if(id==null)continue;
                        library.put(new JSONObject().put("id",id).put("xrayConfigId",id).put("name",node.getString("name")).put("outboundTag","").put("subscriptionId",subId).put("remoteKey",node.getString("key")));added++;
                    }
                    if(subscription!=null)selectedSubscription=subId;store.save(profiles);showXray();refreshHops();xrayStatus.setText(added+" nodes added · "+parsed.optInt("skipped")+" unsupported entries skipped. Add chosen nodes as hops.");if(next!=null)next.run();
                });});
            }catch(Exception failure){runOnUiThread(()->{libraryImporting=false;showXray();error(failure.getMessage());});}
        },"Wayline-subscription-import").start();
    }
    private String readLibraryStream(InputStream source,int limit)throws Exception {try(InputStream in=source;ByteArrayOutputStream bytes=new ByteArrayOutputStream()){byte[] buffer=new byte[8192];int n;while((n=in.read(buffer))!=-1){if(bytes.size()+n>limit)throw new Exception("Subscription output exceeds its limit.");bytes.write(buffer,0,n);}return bytes.toString("UTF-8");}}
    private void exportProfile()throws Exception{saveCurrent();new AlertDialog.Builder(this).setTitle("Export profile").setMessage("Passwords are always excluded. Remove usernames too?").setPositiveButton("Remove usernames",(d,w)->attempt(()->exportFile(true))).setNegativeButton("Keep usernames",(d,w)->attempt(()->exportFile(false))).setNeutralButton("Cancel",null).show();}
    private void exportFile(boolean redact)throws Exception{pendingExport=ProfileStore.exported(current,redact).toString(2);Intent intent=new Intent(Intent.ACTION_CREATE_DOCUMENT).setType("application/json").addCategory(Intent.CATEGORY_OPENABLE).putExtra(Intent.EXTRA_TITLE,"wayline-profile.json");startActivityForResult(intent,3);}
    @Override protected void onActivityResult(int request,int result,Intent data){super.onActivityResult(request,result,data);
        if(request==PICK_XRAY) {
            String target=xrayTarget;
            xrayTarget=null;
            if(result==RESULT_OK && data!=null && data.getData()!=null)
                attempt(()->importXray(data.getData(),target));
            return;
        }
        if(request==1){if(result==RESULT_OK)notificationThenStart();else{awaitingConfig=null;status.setText("VPN permission was declined.");}return;}if(result!=RESULT_OK||data==null||data.getData()==null)return;attempt(()->{if(request==2){try(InputStream in=getContentResolver().openInputStream(data.getData())){ByteArrayOutputStream bytes=new ByteArrayOutputStream();byte[] b=new byte[4096];int n;while((n=in.read(b))!=-1){if(bytes.size()+n>1024*1024)throw new Exception("Profile file is too large.");bytes.write(b,0,n);}String json=bytes.toString("UTF-8");JSONObject p=ProfileStore.imported(json.trim().startsWith("[")?new JSONArray(json).getJSONObject(0):new JSONObject(json));profiles.put(p);store.save(profiles);refreshPicker(profiles.length()-1);}}else if(request==3&&pendingExport!=null){try(OutputStream out=getContentResolver().openOutputStream(data.getData())){out.write(pendingExport.getBytes(StandardCharsets.UTF_8));}pendingExport=null;}});}
}
