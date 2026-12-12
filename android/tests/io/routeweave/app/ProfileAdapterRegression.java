package io.routeweave.app;

import android.content.Context;
import android.content.ContextWrapper;
import android.content.pm.ApplicationInfo;
import android.view.LayoutInflater;
import android.widget.ArrayAdapter;

/** Run with android-all (actual framework classes, not android.jar stubs). */
public final class ProfileAdapterRegression {
    static final class TestContext extends ContextWrapper {
        TestContext(){super(null);}
        @Override public Object getSystemService(String name){
            if(Context.LAYOUT_INFLATER_SERVICE.equals(name))return new TestInflater(this);
            return null;
        }
        @Override public ApplicationInfo getApplicationInfo(){
            ApplicationInfo info=new ApplicationInfo();info.targetSdkVersion=28;return info;
        }
    }
    static final class TestInflater extends LayoutInflater {
        TestInflater(Context context){super(context);}
        @Override public LayoutInflater cloneInContext(Context context){return new TestInflater(context);}
    }
    public static void main(String[] args){
        Context context=new TestContext();
        boolean reproduced=false;
        try{new ArrayAdapter<String>(context,android.R.layout.simple_spinner_item,new String[]{"Profile"}).clear();}
        catch(UnsupportedOperationException original){reproduced=true;if(original.getMessage()!=null)throw new AssertionError("Expected original message-less failure");}
        if(!reproduced)throw new AssertionError("Baseline array-backed adapter should reproduce the reported failure");
        ProfileAdapter repaired=new ProfileAdapter(context,new String[]{"Profile"});
        for(int attempt=0;attempt<20;attempt++){
            repaired.setNotifyOnChange(false);repaired.clear();repaired.add("Renamed "+attempt);repaired.add("Other profile");repaired.notifyDataSetChanged();
            if(repaired.getCount()!=2||!("Renamed "+attempt).equals(repaired.getItem(0)))throw new AssertionError("Profile names lost after refresh");
        }
        System.out.println("PASS: real Android ArrayAdapter reproduces the original Connect failure; repaired profile labels survive 20 save/rename refreshes.");
    }
}
