"""Domain/profile/CLI regression checks without modifying network routes."""
import copy
import io
import json
from pathlib import Path
import runpy
import tempfile
import unittest
from unittest.mock import patch

state=runpy.run_path(str(Path(__file__).with_name('wayline')))
class Domains(unittest.TestCase):
 def test_ip_rules(self):
  rules=state["domain_policy"](dict(mode="exclude",rules=[dict(domain="203.0.113.8/24"),dict(domain="2001:db8::8/32")]))["rules"]
  self.assertEqual([r["domain"] for r in rules],["203.0.113.0/24","2001:db8::/32"])
 def test_regex_and_cli(self):
  expression=r'(?:.*\.)?example\.(?:edu|ac)'
  rule=state['domain_policy'](dict(mode='exclude',rules=[dict(domain=expression,regex=True)]))['rules'][0]
  self.assertTrue(rule['regex']);self.assertEqual(rule['domain'],expression);self.assertFalse(rule['subdomains'])
  for bad in ['[','(?=a)a',r'(a)\1','(?i)example','a{1001}']:
   with self.assertRaises(ValueError):state['domain_regex'](bad)
  g=state['main'].__globals__
  with tempfile.TemporaryDirectory() as folder,patch.dict(g,PROFILES=Path(folder)/'profiles.json'):
   state['save']({'Demo':dict(gateway='gateway.example',username='test')})
   for args in [['--mode','exclude','--add',expression,'--regex'],['--disable','1'],['--enable','1']]:
    with patch('sys.argv',['wayline','domains','Demo',*args]),patch('sys.stdout',new_callable=io.StringIO):state['main']()
   self.assertTrue(state['load']()['Demo']['domainPolicy']['rules'][0]['regex'])
 def test_normalization_and_roundtrip(self):
  p=dict(gateway='gateway.example',username='test',domainPolicy=dict(mode='exclude',rules=[dict(domain='University.Example.',subdomains=True,enabled=False)]),after=[dict(type='http',host='proxy.example',port=8080,domainPolicy=dict(mode='include',rules=[dict(domain='library.example')]))],directDns=['2001:db8::53'])
  normalized=state['normalize'](p);self.assertEqual(normalized['domainPolicy']['rules'][0],dict(domain='university.example',subdomains=True,enabled=False));self.assertEqual(state['normalize'](json.loads(json.dumps(normalized))),normalized)
  self.assertEqual(normalized['after'][0]['domainPolicy']['mode'],'include');self.assertEqual(normalized['directDns'],['2001:db8::53'])
  for invalid in ['https://example.edu','*.example.edu','a..edu']:
   with self.assertRaises(ValueError):state['domain_policy'](dict(mode='exclude',rules=[dict(domain=invalid)]))
 def test_cli_changes_and_restart(self):
  g=state['main'].__globals__
  with tempfile.TemporaryDirectory() as folder,patch.dict(g,PROFILES=Path(folder)/'profiles.json'):
   state['save']({'Demo':dict(gateway='gateway.example',username='test',after=[dict(type='http',host='proxy.example',port=8080)])})
   for args in [['--scope','connection','--mode','exclude','--add','university.example','--subdomains'],['--scope','after:1','--mode','include','--add','library.example'],['--scope','connection','--disable','1']]:
    with patch('sys.argv',['wayline','domains','Demo',*args]),patch('sys.stdout',new_callable=io.StringIO):state['main']()
   p=state['load']()['Demo'];self.assertFalse(p['domainPolicy']['rules'][0]['enabled']);self.assertTrue(p['domainPolicy']['rules'][0]['subdomains']);self.assertEqual(p['after'][0]['domainPolicy']['rules'][0]['domain'],'library.example')
if __name__=='__main__':unittest.main()
