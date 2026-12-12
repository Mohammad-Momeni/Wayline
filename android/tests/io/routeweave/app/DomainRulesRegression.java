package io.routeweave.app;
import java.net.InetAddress;import org.json.*;
public final class DomainRulesRegression {
 public static void main(String[] args)throws Exception {
  JSONObject rule=new JSONObject().put("domain",DomainRules.normalize("University.Example.")).put("subdomains",true).put("enabled",false);
  JSONObject policy=new JSONObject().put("mode","include").put("rules",new JSONArray().put(rule));JSONObject profile=new JSONObject().put("domainPolicy",policy);
  if(DomainRules.activeProfile(profile))throw new AssertionError("disabled include activated");rule.put("enabled",true);if(!DomainRules.activeProfile(profile))throw new AssertionError("enabled include inactive");
  JSONObject copy=new JSONObject(profile.toString());if(!copy.getJSONObject("domainPolicy").getJSONArray("rules").getJSONObject(0).getBoolean("subdomains"))throw new AssertionError("subdomains lost");
  for(String invalid:new String[]{"https://example.edu","*.example.edu","example.edu:443","a..edu"}){try{DomainRules.normalize(invalid);throw new AssertionError("accepted "+invalid);}catch(AssertionError e){throw e;}catch(Exception expected){}}
  if(!DomainRules.normalize("نام.example").startsWith("xn--"))throw new AssertionError("IDNA not normalized");
  if(!DomainRules.normalize("203.0.113.8/24").endsWith("/24")||!DomainRules.normalize("2001:db8::8").contains(":"))throw new AssertionError("IP/CIDR rejected");
  String expression="(?:.*\\.)?example\\.(?:edu|ac)";if(!DomainRules.normalize(expression,true).equals(expression))throw new AssertionError("regex changed");
  for(String invalid:new String[]{"[","(?=a)a","(a)\\1","(?i)example","a{1001}"}){try{DomainRules.normalize(invalid,true);throw new AssertionError("accepted regex "+invalid);}catch(AssertionError e){throw e;}catch(Exception expected){}}
  JSONObject regexProfile=new JSONObject().put("domainPolicy",new JSONObject().put("mode","exclude").put("rules",new JSONArray().put(new JSONObject().put("domain",expression).put("regex",true).put("enabled",true))));if(!new JSONObject(regexProfile.toString()).getJSONObject("domainPolicy").getJSONArray("rules").getJSONObject(0).getBoolean("regex"))throw new AssertionError("regex lost on restart");
  byte[] v6=new byte[60];v6[0]=0x60;v6[6]=6;System.arraycopy(InetAddress.getByName("fdfe:77::2").getAddress(),0,v6,8,16);System.arraycopy(InetAddress.getByName("fd77:6179:6c69::2").getAddress(),0,v6,24,16);v6[40]=0x12;v6[41]=0x34;v6[42]=1;v6[43]=(byte)187;
  PacketFlow flow=PacketFlow.read(v6,0,v6.length);if(flow==null||flow.protocol!=6||flow.sourcePort!=0x1234||flow.destinationPort!=443||flow.source.getAddress().length!=16)throw new AssertionError("IPv6 packet tuple");v6[6]=44;if(PacketFlow.read(v6,0,v6.length)!=null)throw new AssertionError("unclassified fragment accepted");
  ConnectionIntent gate=new ConnectionIntent();long first=gate.begin("one"),second=gate.begin("two");if(!gate.consume("one",first)||gate.consume("one",first))throw new AssertionError("duplicate start consumed");gate.stop("one");if(gate.allowed("one",first)||!gate.allowed("two",second))throw new AssertionError("stop crossed profiles or left a queued retry");long explicit=gate.begin("one");gate.stopThrough(null,second);if(!gate.allowed("one",explicit)||gate.allowed("two",second))throw new AssertionError("delayed notification stop cancelled a newer explicit request");gate.stop("one");if(gate.consume("one",explicit))throw new AssertionError("late permission result revived disconnect");
  System.out.println("PASS: Android domain policy persistence, disabled rules, IDNA normalization and IPv6 flow identity; manual stop rejects stale/duplicate requests and preserves newer explicit connects.");
 }
}
