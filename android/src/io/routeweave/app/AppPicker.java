package io.routeweave.app;

import android.app.*;
import android.content.*;
import android.content.pm.*;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.Drawable;
import android.text.*;
import android.view.*;
import android.widget.*;
import java.util.*;

/** Searchable icon/name/package picker shared by routing and proxy selection. */
final class AppPicker {
    interface Selection { void apply(LinkedHashSet<String> packages); }
    static final class Entry { String name, id; Drawable icon; Entry(String name,String id,Drawable icon){this.name=name;this.id=id;this.icon=icon;} }
    static void show(Activity activity,String title,Set<String> initial,boolean multiple,Selection result){
        PackageManager manager=activity.getPackageManager();LinkedHashMap<String,Entry> inventory=new LinkedHashMap<>();
        for(ResolveInfo info:manager.queryIntentActivities(new Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER),0)){
            String id=info.activityInfo.packageName;if(id.equals(activity.getPackageName()))continue;inventory.put(id,new Entry(info.loadLabel(manager).toString(),id,null));
        }
        // These non-launchable helpers perform downloads/sign-in on behalf of
        // visible apps and must be selectable for include-only VPN/hop rules.
        for(String id:new String[]{"com.google.android.gms","com.google.android.gsf","com.android.vending","com.android.providers.downloads"})
            if(!inventory.containsKey(id))try{ApplicationInfo info=manager.getApplicationInfo(id,0);inventory.put(id,new Entry(manager.getApplicationLabel(info).toString(),id,null));}catch(PackageManager.NameNotFoundException ignored){}
        for(String id:initial)if(!inventory.containsKey(id))try{ApplicationInfo info=manager.getApplicationInfo(id,0);inventory.put(id,new Entry(manager.getApplicationLabel(info).toString(),id,null));}catch(PackageManager.NameNotFoundException ignored){}
        ArrayList<Entry> all=new ArrayList<>(inventory.values());all.sort((a,b)->a.name.compareToIgnoreCase(b.name));LinkedHashSet<String> chosen=new LinkedHashSet<>(initial);ArrayList<Entry> visible=new ArrayList<>(all);
        boolean dark=activity.getSharedPreferences("appearance",0).getBoolean("dark",true);int foreground=Color.parseColor(dark?"#E4EDF7":"#1C293E"),muted=Color.parseColor(dark?"#A8BACD":"#53667A");float density=activity.getResources().getDisplayMetrics().density;
        int background=Color.parseColor(dark?"#101823":"#F1F5F8"),surface=Color.parseColor(dark?"#1B2838":"#FFFFFF"),accent=Color.parseColor(dark?"#53D9C3":"#116D66");
        Dialog dialog=new Dialog(activity);dialog.requestWindowFeature(Window.FEATURE_NO_TITLE);dialog.getWindow().setBackgroundDrawable(new android.graphics.drawable.ColorDrawable(background));
        LinearLayout panel=new LinearLayout(activity);panel.setOrientation(1);int gap=(int)(18*density);panel.setPadding(gap,gap,gap,gap);panel.setBackgroundColor(background);
        panel.setOnApplyWindowInsetsListener((view,insets)->{view.setPadding(gap+insets.getSystemWindowInsetLeft(),gap+insets.getSystemWindowInsetTop(),gap+insets.getSystemWindowInsetRight(),gap+insets.getSystemWindowInsetBottom());return insets;});
        LinearLayout toolbar=new LinearLayout(activity);toolbar.setGravity(Gravity.CENTER_VERTICAL);TextView heading=new TextView(activity);heading.setText(title);heading.setTextColor(foreground);heading.setTextSize(21);heading.setTypeface(null,Typeface.BOLD);toolbar.addView(heading,new LinearLayout.LayoutParams(0,-2,1));Button cancel=action(activity,"Cancel",surface,foreground,density);cancel.setOnClickListener(v->dialog.dismiss());toolbar.addView(cancel);panel.addView(toolbar);
        EditText search=InputFields.create(activity);search.setSingleLine(true);search.setHint("Search apps or packages");search.setHintTextColor(muted);search.setTextColor(foreground);search.setTextSize(15);search.setPadding(gap,gap/2,gap,gap/2);search.setBackground(shape(surface,surface,density));LinearLayout.LayoutParams searchLayout=new LinearLayout.LayoutParams(-1,(int)(50*density));searchLayout.topMargin=gap;panel.addView(search,searchLayout);
        LinearLayout filters=new LinearLayout(activity);filters.setGravity(Gravity.CENTER_VERTICAL);TextView count=new TextView(activity);count.setTextColor(muted);filters.addView(count,new LinearLayout.LayoutParams(0,-2,1));CheckBox selectedOnly=new CheckBox(activity);selectedOnly.setText("Selected only");selectedOnly.setTextColor(foreground);selectedOnly.setButtonTintList(android.content.res.ColorStateList.valueOf(accent));filters.addView(selectedOnly);panel.addView(filters);
        ListView list=new ListView(activity);list.setDivider(new android.graphics.drawable.ColorDrawable(background));list.setDividerHeight((int)(8*density));list.setPadding(0,(int)(6*density),0,(int)(6*density));list.setClipToPadding(false);panel.addView(list,new LinearLayout.LayoutParams(-1,0,1));
        BaseAdapter adapter=new BaseAdapter(){
            public int getCount(){return visible.size();}public Entry getItem(int index){return visible.get(index);}public long getItemId(int index){return index;}
            public View getView(int position,View reused,ViewGroup parent){
                Entry entry=getItem(position);LinearLayout row=new LinearLayout(activity);row.setGravity(Gravity.CENTER_VERTICAL);row.setPadding(gap,gap/2,gap,gap/2);row.setMinimumHeight((int)(76*density));row.setBackground(shape(surface,chosen.contains(entry.id)?accent:surface,density));
                ImageView icon=new ImageView(activity);if(entry.icon==null)try{entry.icon=manager.getApplicationIcon(entry.id);}catch(Exception ignored){}icon.setImageDrawable(entry.icon);row.addView(icon,new LinearLayout.LayoutParams((int)(38*density),(int)(38*density)));
                LinearLayout labels=new LinearLayout(activity);labels.setOrientation(1);labels.setPadding(gap,0,gap/2,0);TextView name=new TextView(activity);name.setText(entry.name);name.setTextSize(15);name.setTextColor(foreground);name.setTypeface(null,Typeface.BOLD);labels.addView(name);TextView details=new TextView(activity);details.setText(entry.id);details.setTextSize(11);details.setTextColor(muted);details.setMaxLines(2);labels.addView(details);row.addView(labels,new LinearLayout.LayoutParams(0,-2,1));
                CompoundButton check=multiple?new CheckBox(activity):new RadioButton(activity);check.setButtonTintList(android.content.res.ColorStateList.valueOf(accent));check.setChecked(chosen.contains(entry.id));check.setClickable(false);check.setFocusable(false);row.addView(check);row.setContentDescription(entry.name+", "+entry.id+(chosen.contains(entry.id)?", selected":""));return row;
            }
        };list.setAdapter(adapter);
        Runnable summary=()->count.setText(multiple?chosen.size()+" selected · "+visible.size()+" apps":visible.size()+" apps · select one");summary.run();
        Runnable filter=()->{String query=search.getText().toString().trim().toLowerCase(Locale.ROOT);visible.clear();for(Entry entry:all)if((!selectedOnly.isChecked()||chosen.contains(entry.id))&&(entry.name.toLowerCase(Locale.ROOT).contains(query)||entry.id.toLowerCase(Locale.ROOT).contains(query)))visible.add(entry);adapter.notifyDataSetChanged();summary.run();};
        list.setOnItemClickListener((parent,view,index,id)->{String value=visible.get(index).id;if(multiple){if(!chosen.remove(value))chosen.add(value);}else{chosen.clear();chosen.add(value);}filter.run();});
        selectedOnly.setOnCheckedChangeListener((v,checked)->filter.run());
        search.addTextChangedListener(new TextWatcher(){public void beforeTextChanged(CharSequence s,int start,int count,int after){}public void onTextChanged(CharSequence s,int start,int before,int count){filter.run();}public void afterTextChanged(Editable e){}});
        LinearLayout footer=new LinearLayout(activity);footer.setOrientation(1);Button clear=action(activity,"Clear selection",surface,foreground,density);clear.setOnClickListener(v->{chosen.clear();filter.run();});footer.addView(clear,new LinearLayout.LayoutParams(-1,(int)(48*density)));
        Button apply=action(activity,multiple?"Apply selection":"Use selected app",accent,background,density);apply.setOnClickListener(v->{if(!multiple&&chosen.isEmpty())return;result.apply(new LinkedHashSet<>(chosen));dialog.dismiss();});LinearLayout.LayoutParams applyLayout=new LinearLayout.LayoutParams(-1,(int)(52*density));applyLayout.topMargin=(int)(10*density);footer.addView(apply,applyLayout);panel.addView(footer);
        dialog.setContentView(panel);dialog.getWindow().setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_STATE_ALWAYS_HIDDEN|WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE);dialog.show();dialog.getWindow().setLayout(-1,-1);dialog.getWindow().setStatusBarColor(background);dialog.getWindow().setNavigationBarColor(background);

    }
    private static android.graphics.drawable.GradientDrawable shape(int color,int border,float density){android.graphics.drawable.GradientDrawable d=new android.graphics.drawable.GradientDrawable();d.setColor(color);d.setCornerRadius(12*density);d.setStroke((int)Math.max(1,density),border);return d;}
    private static Button action(Activity activity,String title,int background,int foreground,float density){Button b=new Button(activity);b.setText(title);b.setAllCaps(false);b.setTextSize(14);b.setTextColor(foreground);b.setMinimumHeight((int)(48*density));b.setMinHeight((int)(48*density));b.setBackground(shape(background,background,density));b.setPadding((int)(16*density),0,(int)(16*density),0);return b;}
}
