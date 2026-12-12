package io.routeweave.app;

import java.io.*;
import java.net.*;

/** Android 8/9 expose socket owners in proc; Android 10+ uses the VPN owner API. */
final class LegacySocketOwner {
    static int lookup(int protocol,InetAddress source,int sourcePort,InetAddress destination,int destinationPort)throws IOException {
        String table=protocol==6?"tcp":"udp";
        boolean readable=false;IOException denied=null;
        for(String suffix:new String[]{"","6"})try(BufferedReader reader=new BufferedReader(new FileReader("/proc/net/"+table+suffix))) {
            readable=true;
            String line;while((line=reader.readLine())!=null){int uid=parse(line,protocol,source,sourcePort,destination,destinationPort);if(uid>=0)return uid;}
        }catch(IOException error){denied=error;}
        if(!readable&&denied!=null)throw denied;
        return -1;
    }
    static int parse(String line,int protocol,InetAddress source,int sourcePort,InetAddress destination,int destinationPort) {
        try {
            String[] fields=line.trim().split("\\s+");if(fields.length<8)return -1;
            String[] local=fields[1].split(":"),remote=fields[2].split(":");
            if(Integer.parseInt(local[1],16)!=sourcePort)return -1;
            InetAddress localAddress=address(local[0]),remoteAddress=address(remote[0]);
            if(!localAddress.isAnyLocalAddress()&&!localAddress.equals(source))return -1;
            int remotePort=Integer.parseInt(remote[1],16);
            if(!(protocol==17&&remotePort==0&&remoteAddress.isAnyLocalAddress()) && (remotePort!=destinationPort||!remoteAddress.equals(destination)))return -1;
            return Integer.parseInt(fields[7]);
        }catch(Exception invalid){return -1;}
    }
    private static InetAddress address(String hex)throws UnknownHostException {
        byte[] bytes=new byte[hex.length()/2];
        for(int block=0;block<bytes.length;block+=4)for(int i=0;i<4;i++)bytes[block+i]=(byte)Integer.parseInt(hex.substring((block+3-i)*2,(block+4-i)*2),16);
        return InetAddress.getByAddress(bytes);
    }
}
