package io.routeweave.app;

import java.util.*;

/** Per-flow app identity selects the ordered subset; it never bypasses the VPN. */
final class HopPolicy {
    final String mode;
    final Set<Integer> uids;
    HopPolicy(String mode,Set<Integer> uids) {this.mode=mode;this.uids=uids;}
    boolean applies(int uid) {return "include".equals(mode)?uids.contains(uid):!"exclude".equals(mode)||!uids.contains(uid);}
    static int mask(List<HopPolicy> policies,int uid) {int mask=0;for(int i=0;i<policies.size();i++)if(policies.get(i).applies(uid))mask|=1<<i;return mask;}
}
