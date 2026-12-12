package io.routeweave.app;
import java.net.*;
import java.util.Arrays;
/** Parse only complete TCP/UDP headers; fragments and unknown extensions fail closed. */
final class PacketFlow {
    final InetAddress source,destination;final int protocol,offset,sourcePort,destinationPort;
    private PacketFlow(byte[] data,int sourceStart,int destinationStart,int size,int offset,int protocol)throws Exception {
        source=InetAddress.getByAddress(Arrays.copyOfRange(data,sourceStart,sourceStart+size));destination=InetAddress.getByAddress(Arrays.copyOfRange(data,destinationStart,destinationStart+size));this.offset=offset;this.protocol=protocol;sourcePort=(data[offset]&255)*256+(data[offset+1]&255);destinationPort=(data[offset+2]&255)*256+(data[offset+3]&255);
    }
    static PacketFlow read(byte[] data,int start,int count)throws Exception {
        if(count<20)return null;int version=(data[start]>>4)&15,offset,protocol,source,destination,size;
        if(version==4){offset=start+(data[start]&15)*4;if(offset<start+20||(data[start+6]&63)!=0||data[start+7]!=0)return null;protocol=data[start+9]&255;source=start+12;destination=start+16;size=4;}
        else if(version==6&&count>=40){offset=start+40;protocol=data[start+6]&255;source=start+8;destination=start+24;size=16;int steps=0;while(protocol==0||protocol==43||protocol==60){if(++steps>8||offset+2>start+count)return null;int next=data[offset]&255;offset+=((data[offset+1]&255)+1)*8;protocol=next;}}
        else return null;
        if((protocol!=6&&protocol!=17)||offset+4>start+count)return null;return new PacketFlow(data,source,destination,size,offset,protocol);
    }
}
