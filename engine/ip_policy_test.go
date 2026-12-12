package main

import (
	"context"
	"net/netip"
	"testing"
)

func TestIPRulesExactCIDRAndRoutePriority(t *testing.T) {
	for _, item := range []struct{ rule, yes, no string }{{"203.0.113.8", "203.0.113.8", "203.0.113.9"}, {"203.0.113.8/24", "203.0.113.200", "203.0.114.1"}, {"2001:db8::8", "2001:db8::8", "2001:db8::9"}, {"2001:db8::8/32", "2001:db8:1::1", "2001:db9::1"}} {
		p := DomainPolicy{Mode: "exclude", Rules: []DomainRule{{Domain: item.rule}}}
		if e := p.validate(); e != nil {
			t.Fatal(e)
		}
		if p.use(item.yes, true) || !p.use(item.no, true) || !p.use("university.example", true) {
			t.Fatal(item)
		}
	}
	for _, bad := range []string{"203.0.113.8/33", "2001:db8::/129", "fe80::1%eth0", "203.0.113.8/-1"} {
		if _, e := canonicalDomain(bad); e == nil {
			t.Fatal(bad)
		}
	}
	r, rec := domainFixture(t)
	r.config.DomainPolicy = DomainPolicy{Mode: "exclude", Rules: []DomainRule{{Domain: "203.0.113.0/24"}, {Domain: "2001:db8::/32"}}}
	for _, target := range []string{"203.0.113.8:443", "[2001:db8::8]:443"} {
		rec.reset()
		conn, e := r.dial(1, false)(context.Background(), "tcp", target)
		if e != nil {
			t.Fatal(e)
		}
		conn.Close()
		if !rec.contains("direct tcp " + target) {
			t.Fatal(rec.calls)
		}
	}
	conn, e := r.flaggedDial(1, 4)(context.Background(), "tcp", "203.0.113.8:443")
	if e != nil {
		t.Fatal("explicit IP bypass lost to unknown app identity", e)
	}
	conn.Close()
	r.config.DomainPolicy = DomainPolicy{}
	r.config.After[0].DomainPolicy = DomainPolicy{Mode: "exclude", Rules: []DomainRule{{Domain: "203.0.113.0/24"}}}
	dial, target, _, e := r.target("203.0.113.8:443", 1, false)
	if e != nil {
		t.Fatal(e)
	}
	rec.reset()
	conn, e = dial(context.Background(), "tcp", target)
	if e != nil {
		t.Fatal(e)
	}
	conn.Close()
	if rec.contains("after tcp") {
		t.Fatal("IP hop exclusion ignored", rec.calls)
	}
	slot, e := r.leases.allocate("other.example")
	if e != nil {
		t.Fatal(e)
	}
	name, _, e := r.leases.lookup(leaseAddress(slot, false))
	if e != nil || name != "other.example" {
		t.Fatal(name, e)
	}
	if r.config.After[0].DomainPolicy.match(name) {
		t.Fatal("IP rule inferred from shared server")
	}
	if !netip.MustParsePrefix("2001:db8::/32").Contains(netip.MustParseAddr("2001:db8::8")) {
		t.Fatal("fixture")
	}
}
