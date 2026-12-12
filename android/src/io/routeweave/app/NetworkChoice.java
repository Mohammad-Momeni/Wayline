package io.routeweave.app;

import java.util.List;
import java.util.Objects;

/** Pure selection policy: a VPN or a suspended/unconfigured link is never upstream. */
final class NetworkChoice {
    static final class Candidate<T> {
        final T id;
        final boolean internet,vpn,ready,validated,wifi;
        Candidate(T id,boolean internet,boolean vpn,boolean ready,boolean validated,boolean wifi) {
            this.id=id;this.internet=internet;this.vpn=vpn;this.ready=ready;this.validated=validated;this.wifi=wifi;
        }
    }
    static <T> T choose(List<Candidate<T>> candidates,T preferred,T current) {
        T best=null;int score=-1;
        for(Candidate<T> candidate:candidates) {
            if(!candidate.internet || candidate.vpn || !candidate.ready)continue;
            int rank=(candidate.validated?8:0)+(Objects.equals(candidate.id,preferred)?4:0)+(candidate.wifi?2:0)+(Objects.equals(candidate.id,current)?1:0);
            if(rank>score){best=candidate.id;score=rank;}
        }
        return best;
    }
}
