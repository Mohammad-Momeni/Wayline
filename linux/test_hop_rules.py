"""Portable routing metadata checks; never starts a VPN or modifies system routes."""
import importlib.util
from importlib.machinery import SourceFileLoader
from pathlib import Path
import unittest
from unittest.mock import patch

path=Path(__file__).with_name('wayline')
spec=importlib.util.spec_from_loader('wayline_client',SourceFileLoader('wayline_client',str(path)))
client=importlib.util.module_from_spec(spec);spec.loader.exec_module(client)

class HopRules(unittest.TestCase):
    def profile(self):
        return dict(gateway='gateway.example.invalid',username='test',mode='vpn',after=[dict(type='socks5',host='proxy.example.invalid',port=1080,appFilterMode='include',appFilterApps=['/usr/bin/browser']),dict(type='http',host='exit.example.invalid',port=8080,appFilterMode='exclude',appFilterApps=['/usr/bin/player'])])
    def test_profile_and_session(self):
        profile=self.profile();normalized=client.normalize(profile)
        with patch.object(client.os,'geteuid',return_value=1000,create=True):session=client.session_config(profile)
        self.assertEqual(normalized['after'],session['after'])
        self.assertEqual(session['after'][0]['appFilterMode'],'include')
        self.assertEqual(session['after'][1]['appFilterApps'],['/usr/bin/player'])
    def test_portable(self):
        for hop in client.normalize(self.profile(),portable=True)['after']:
            self.assertEqual(hop['appFilterMode'],'all');self.assertEqual(hop['appFilterApps'],[])
    def test_xray_reference(self):
        profile=self.profile();profile['after']=[dict(type='xray',xrayId='saved',appFilterMode='exclude',appFilterApps=['/usr/bin/player'])]
        hop=client.normalize(profile)['after'][0];self.assertEqual(hop['xrayId'],'saved');self.assertEqual(hop['appFilterMode'],'exclude')
    def test_invalid(self):
        for paths in [['relative'],['/usr/bin/a\0b']]:
            profile=self.profile();profile['after'][0]['appFilterApps']=paths
            with self.assertRaises(ValueError):client.normalize(profile)
        profile=self.profile();profile['before']=profile.pop('after')
        with self.assertRaises(ValueError):client.normalize(profile)

if __name__=='__main__':unittest.main()
