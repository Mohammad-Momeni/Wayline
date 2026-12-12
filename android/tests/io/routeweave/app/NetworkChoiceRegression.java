package io.routeweave.app;

import java.util.*;

public final class NetworkChoiceRegression {
    static NetworkChoice.Candidate<String> link(String id,boolean validated,boolean wifi) {
        return new NetworkChoice.Candidate<>(id,true,false,true,validated,wifi);
    }
    static void expect(String value,List<NetworkChoice.Candidate<String>> links,String preferred,String current) {
        String actual=NetworkChoice.choose(links,preferred,current);
        if(!Objects.equals(value,actual))throw new AssertionError("Expected "+value+", got "+actual);
    }
    public static void main(String[] args) {
        NetworkChoice.Candidate<String> mobile=link("mobile",true,false),wifi=link("wifi",true,true);
        NetworkChoice.Candidate<String> vpn=new NetworkChoice.Candidate<>("vpn",true,true,true,true,true);
        expect("mobile",Arrays.asList(mobile,vpn),"vpn","mobile");
        // VPN becoming the default must not hide a restored physical network.
        expect("mobile",Arrays.asList(vpn,mobile),"vpn",null);
        expect("mobile",Arrays.asList(mobile,wifi),"mobile","mobile");
        expect("mobile",Arrays.asList(wifi,mobile),"mobile","mobile");
        expect("wifi",Arrays.asList(mobile,wifi),"wifi","mobile");
        expect("mobile",Arrays.asList(mobile,link("wifi",false,true)),"wifi","mobile");
        expect("mobile",Arrays.asList(mobile,new NetworkChoice.Candidate<>("suspended",true,false,false,true,true)),"suspended","mobile");
        expect(null,Arrays.asList(vpn),"vpn","mobile");
        expect("wifi",Arrays.asList(wifi),"wifi","mobile");
        // A temporarily unvalidated carrier remains usable (restricted networks
        // may block Android's validation probes but permit the VPN gateway).
        expect("mobile",Arrays.asList(link("mobile",false,false)),"mobile",null);
        expect(null,Arrays.asList(new NetworkChoice.Candidate<>("local",false,false,true,true,true)),"local",null);
        System.out.println("PASS: VPN-default isolation, restoration, handover, suspended links and stable secondary-network selection.");
    }
}
