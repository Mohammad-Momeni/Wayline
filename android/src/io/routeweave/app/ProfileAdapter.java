package io.routeweave.app;

import android.content.Context;
import android.widget.ArrayAdapter;
import java.util.ArrayList;
import java.util.Arrays;

/** Spinner labels must stay mutable across profile saves and renames. */
class ProfileAdapter extends ArrayAdapter<String> {
    ProfileAdapter(Context context,String[] labels) {
        super(context,android.R.layout.simple_spinner_item,new ArrayList<>(Arrays.asList(labels)));
    }
}
