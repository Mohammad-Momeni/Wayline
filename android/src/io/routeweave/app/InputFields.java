package io.routeweave.app;

import android.content.Context;
import android.view.inputmethod.InputMethodManager;
import android.widget.EditText;

/** Keep Android's editor defaults even when the field background is customized. */
final class InputFields {
    static EditText create(Context context) {
        EditText field=new EditText(context,null,android.R.attr.editTextStyle);
        field.setFocusable(true);
        field.setFocusableInTouchMode(true);
        field.setShowSoftInputOnFocus(true);
        // Some OEMs do not reopen the IME when an already-focused editor is tapped.
        field.setOnClickListener(view->{
            if(field.isEnabled() && field.requestFocus()) field.post(()->{
                if(field.hasWindowFocus() && field.isFocused())
                    ((InputMethodManager)context.getSystemService(Context.INPUT_METHOD_SERVICE))
                        .showSoftInput(field,InputMethodManager.SHOW_IMPLICIT);
            });
        });
        return field;
    }
}
