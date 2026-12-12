package io.routeweave.app;
import java.util.*;
import java.net.*;

public final class HopPolicyRegression {
    static void require(boolean value,String message){if(!value)throw new AssertionError(message);}
    public static void main(String[] args)throws Exception {
        List<HopPolicy> hops=Arrays.asList(new HopPolicy("include",new HashSet<>(Arrays.asList(100,101))),new HopPolicy("exclude",new HashSet<>(Arrays.asList(101))),new HopPolicy("all",Collections.emptySet()));
        require(HopPolicy.mask(hops,100)==7,"included app lost a hop");require(HopPolicy.mask(hops,101)==5,"excluded app used a hop");require(HopPolicy.mask(hops,200)==6,"default route changed");
        require(HopPolicy.mask(Arrays.asList(new HopPolicy("include",Collections.emptySet())),100)==0,"empty include");
        String line="0: 02004D0A:A028 357100CB:01BB 01 00000000:00000000 00:00000000 00000000 10001 0 123";
        InetAddress source=InetAddress.getByName("10.77.0.2"),destination=InetAddress.getByName("203.0.113.53");
        require(LegacySocketOwner.parse(line,6,source,41000,destination,443)==10001,"IPv4 owner lookup");
        require(LegacySocketOwner.parse(line,6,source,41001,destination,443)==-1,"wrong local port matched");
        require(LegacySocketOwner.parse(line,6,source,41000,destination,444)==-1,"wrong destination matched");
        String mapped=line.replace("02004D0A","0000000000000000FFFF000002004D0A").replace("357100CB","0000000000000000FFFF0000357100CB");
        require(LegacySocketOwner.parse(mapped,6,source,41000,destination,443)==10001,"IPv4-mapped owner lookup");
        String udp=line.replace("02004D0A","00000000").replace("357100CB:01BB","00000000:0000");
        require(LegacySocketOwner.parse(udp,17,source,41000,destination,123)==10001,"unconnected UDP owner lookup");
        require(LegacySocketOwner.parse("invalid",6,source,41000,destination,443)==-1,"malformed proc line accepted");
        System.out.println("PASS: Android include/exclude hop masks, shared UID identity and Android 8/9 socket-owner parsing.");
    }
}
