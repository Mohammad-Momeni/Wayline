package io.routeweave.app;
import java.util.*;
final class ShortcutGesture{
 static String normalize(String value)throws Exception{value=value.trim().toUpperCase(Locale.ROOT);if(value.isEmpty())return "";String[] parts=value.split("\\+",-1);if(parts.length<2||!parts[parts.length-1].matches("[A-Z0-9]"))throw new Exception("Use a shortcut like Ctrl+Shift+D.");Set<String> mods=new HashSet<>();for(int i=0;i<parts.length-1;i++)if(!Arrays.asList("CTRL","ALT","SHIFT").contains(parts[i])||!mods.add(parts[i]))throw new Exception("Use each modifier once: Ctrl, Alt, Shift.");return (mods.contains("CTRL")?"CTRL+":"")+(mods.contains("ALT")?"ALT+":"")+(mods.contains("SHIFT")?"SHIFT+":"")+parts[parts.length-1];}
}
