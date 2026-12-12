import runpy,unittest
from pathlib import Path
client=runpy.run_path(str(Path(__file__).with_name("wayline")))
class SubscriptionTests(unittest.TestCase):
 def test_edit_and_both_delete_policies(self):
  sub=dict(id="source",name="Old",url="https://example.invalid/old");node=dict(id="node",subscriptionId="source",remoteKey="key");profile=dict(subscriptions=[sub],xrays=[node],after=[dict(type="xray",xrayId="node")])
  client["edit_subscription"](sub,"New","https://example.invalid/new");self.assertEqual(sub["id"],"source")
  client["remove_subscription"](profile,"source");self.assertEqual(node["subscriptionId"],"");self.assertEqual(len(profile["after"]),1)
  node["subscriptionId"]="source";profile["subscriptions"].append(sub);self.assertEqual(len(client["remove_subscription"](profile,"source",True)),1);self.assertFalse(profile["xrays"]);self.assertFalse(profile["after"])
 def test_invalid_source(self):
  with self.assertRaises(ValueError):client["edit_subscription"]({},"Name","http://example.invalid/sub")
if __name__=="__main__":unittest.main()
