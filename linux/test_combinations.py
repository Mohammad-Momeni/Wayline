"""Combination/subscription lifecycle checks without external network or VPN access."""
import copy
import io
import json
from pathlib import Path
import runpy
import tempfile
from types import SimpleNamespace
import unittest
from unittest.mock import patch

client=SimpleNamespace(**runpy.run_path(str(Path(__file__).with_name('wayline'))))
state=client.save.__globals__

class Combinations(unittest.TestCase):
    def test_legacy_and_optional_credentials(self):
        with self.assertRaises(ValueError):client.normalize({})
        profile=dict(mainVpnEnabled=False,mode='proxy',after=[dict(type='http',host='proxy.invalid',port=8080)])
        self.assertFalse(client.normalize(profile)['mainVpnEnabled'])
        with patch.object(client.os,'geteuid',return_value=1000,create=True):
            self.assertFalse(client.session_config(profile)['mainVpnEnabled'])
        profile.update(id='isolated')
        child=SimpleNamespace(returncode=0,stdout=io.BytesIO(),stdin=io.BytesIO(),wait=lambda **kw:0)
        with patch.dict(state,start_session=lambda *args,**kw:child,secret_tool=lambda *args,**kw:self.fail('Proxy-only profile read VPN credentials')):
            with patch.object(client.os,'geteuid',return_value=1000,create=True):client.connect(profile)

    def test_duplicate_is_independent_and_subscription_export_is_private(self):
        with tempfile.TemporaryDirectory() as folder:
            location=Path(folder)/'profiles.json'
            config=Path(folder)/'node.json';config.write_text('{"outbounds":[]}')
            profiles={'A':dict(id='original',mainVpnEnabled=False,mode='proxy',before=[],after=[dict(type='xray',xrayId='node',enabled=True)],xrays=[dict(id='node',name='Exit',configFile=str(config))],subscriptions=[dict(id='sub',url='https://subscription.invalid/private-token')])}
            with patch.dict(state,PROFILES=location):
                clone=client.duplicate_profile(profiles,'A','B')
                self.assertNotEqual(clone['id'],profiles['A']['id'])
                self.assertNotEqual(clone['xrays'][0]['configFile'],str(config))
                clone['after'][0]['enabled']=False
                self.assertTrue(profiles['A']['after'][0]['enabled'])
                exported=client.normalize(clone,portable=True)
                self.assertNotIn('private-token',json.dumps(exported));self.assertNotIn('subscriptions',exported)
                self.assertFalse(exported['mainVpnEnabled'])

    def test_subscription_refresh_preserves_chain_references(self):
        result=SimpleNamespace(returncode=0,stdout=json.dumps(dict(nodes=[dict(key='stable',name='Named node',config=dict(outbounds=[]))],skipped=1)).encode())
        profile=dict(mainVpnEnabled=False,after=[],xrays=[])
        with tempfile.TemporaryDirectory() as folder,patch.dict(state,PROFILES=Path(folder)/'profiles.json'),patch.object(client.subprocess,'run',return_value=result):
            self.assertEqual(client.import_library(profile,'https://subscription.invalid/private-token'),(1,1))
            node=profile['xrays'][0];profile['after'].append(dict(type='xray',xrayId=node['id'],enabled=True))
            chain=copy.deepcopy(profile['after'])
            self.assertEqual(client.import_library(profile,'https://subscription.invalid/private-token'),(0,1))
            self.assertEqual(chain,profile['after']);self.assertEqual(len(profile['xrays']),1)

if __name__=='__main__':unittest.main()
