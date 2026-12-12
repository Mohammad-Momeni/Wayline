package io.routeweave.app;
import android.service.quicksettings.*;import android.content.Intent;
public final class DisconnectTile extends TileService{
 @Override public void onStartListening(){Tile tile=getQsTile();if(tile!=null){tile.setState(TunnelService.running?Tile.STATE_ACTIVE:Tile.STATE_INACTIVE);tile.setLabel("Disconnect Wayline");tile.updateTile();}}
 @Override public void onClick(){{long cutoff=ConnectionIntent.shared.version();ConnectionIntent.shared.stopThrough(null,cutoff);if(TunnelService.running||TunnelService.vpnProfile!=null)startService(new Intent(this,TunnelService.class).setAction(TunnelService.STOP).putExtra("requestCutoff",cutoff));}onStartListening();}
}
