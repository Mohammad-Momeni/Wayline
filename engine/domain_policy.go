package main

import (
	"errors"
	"fmt"
	"net"
	"net/netip"
	"regexp"
	"sort"
	"strings"
)

// Domain policies override app selection, but never classify a real IP address
// from DNS history. A hostname must come from the proxy request or our DNS lease.
type DomainRule struct {
	Domain     string `json:"domain"`
	Subdomains bool   `json:"subdomains,omitempty"`
	Enabled    *bool  `json:"enabled,omitempty"`
	Regex      bool   `json:"regex,omitempty"`
	expression *regexp.Regexp
}

// Match the complete canonical ASCII hostname. RE2 keeps matching linear-time.
// The portable subset is also accepted by the three frontend validators.
func compileDomainRegex(value string) (*regexp.Regexp, error) {
	if len(value) == 0 || len(value) > 1024 {
		return nil, errors.New("use a regex between 1 and 1024 ASCII characters")
	}
	escaped := false
	for i, c := range value {
		if c < 32 || c > 126 {
			return nil, errors.New("regex uses ASCII hostnames; use xn-- for international names")
		}
		if escaped {
			if !strings.ContainsRune(`\.^$|?*+(){}[]dDsSwWbB-`, c) {
				return nil, errors.New("unsupported regex escape; backreferences are not supported")
			}
			escaped = false
		} else if c == '\\' {
			escaped = true
		} else if c == '(' && i+1 < len(value) && value[i+1] == '?' && !strings.HasPrefix(value[i:], "(?:") {
			return nil, errors.New("lookarounds and inline flags are not supported")
		}
	}
	return regexp.Compile(`\A(?i:` + value + `)\z`)
}

type DomainPolicy struct {
	Mode  string       `json:"mode,omitempty"`
	Rules []DomainRule `json:"rules,omitempty"`
}

func canonicalDomain(value string) (string, error) {
	value = strings.ToLower(strings.TrimSuffix(strings.TrimSpace(value), "."))
	if ip, e := netip.ParseAddr(value); e == nil && ip.Zone() == "" {
		return ip.Unmap().String(), nil
	}
	if prefix, e := netip.ParsePrefix(value); e == nil && prefix.Addr().Zone() == "" {
		return prefix.Masked().String(), nil
	}
	if value == "" || len(value) > 253 || net.ParseIP(value) != nil {
		return "", errors.New("enter a domain name, without a URL, port or IP address")
	}
	for _, label := range strings.Split(value, ".") {
		if len(label) == 0 || len(label) > 63 || label[0] == '-' || label[len(label)-1] == '-' {
			return "", errors.New("invalid domain label")
		}
		for _, c := range label {
			if c != '-' && !(c >= 'a' && c <= 'z') && !(c >= '0' && c <= '9') {
				return "", errors.New("use a domain name (international names must use IDNA / xn-- format)")
			}
		}
	}
	return value, nil
}
func (p DomainPolicy) active() bool {
	if p.Mode != "include" && p.Mode != "exclude" {
		return false
	}
	for _, r := range p.Rules {
		if r.Enabled == nil || *r.Enabled {
			return true
		}
	}
	return false
}
func (p DomainPolicy) match(name string) bool {
	for _, r := range p.Rules {
		if r.Enabled != nil && !*r.Enabled {
			continue
		}
		if r.Regex {
			if _, e := netip.ParseAddr(name); e == nil {
				continue
			}
			expression := r.expression
			if expression == nil {
				expression, _ = compileDomainRegex(r.Domain)
			}
			if expression != nil && expression.MatchString(name) {
				return true
			}
			continue
		}
		d, _ := canonicalDomain(r.Domain)
		if ip, e := netip.ParseAddr(name); e == nil {
			if prefix, e := netip.ParsePrefix(d); e == nil && prefix.Contains(ip.Unmap()) {
				return true
			}
			if target, e := netip.ParseAddr(d); e == nil && target.Unmap() == ip.Unmap() {
				return true
			}
			continue
		}
		if name == d || r.Subdomains && strings.HasSuffix(name, "."+d) {
			return true
		}
	}
	return false
}

// Exclude only overrides matches. Include selects only the listed domains.
// With no enabled rules, even an include policy leaves old behavior unchanged.
func (p DomainPolicy) use(name string, fallback bool) bool {
	if !p.active() {
		return fallback
	}
	if p.Mode == "include" {
		return p.match(name)
	}
	if p.match(name) {
		return false
	}
	return fallback
}
func (p DomainPolicy) validate() error {
	if p.Mode != "" && p.Mode != "all" && p.Mode != "include" && p.Mode != "exclude" {
		return errors.New("invalid domain rule mode")
	}
	if len(p.Rules) > 512 {
		return errors.New("at most 512 domain rules are supported per policy")
	}
	for i := range p.Rules {
		r := &p.Rules[i]
		if r.Regex {
			expression, e := compileDomainRegex(r.Domain)
			if e != nil {
				return fmt.Errorf("invalid domain regex: %w", e)
			}
			r.expression = expression
			continue
		}
		if _, e := canonicalDomain(r.Domain); e != nil {
			return fmt.Errorf("invalid domain rule: %w", e)
		}
	}
	return nil
}
func (c Config) domainActive() bool {
	if c.DomainPolicy.active() || c.AfterDomainPolicy.active() {
		return true
	}
	for _, h := range activeHops(c.After) {
		if h.DomainPolicy.active() {
			return true
		}
	}
	return false
}
func (c Config) domainMask(name string, baseline uint8) uint8 {
	full := uint8((1 << len(c.After)) - 1)
	if c.AfterDomainPolicy.active() {
		if c.AfterDomainPolicy.Mode == "include" {
			if !c.AfterDomainPolicy.match(name) {
				return 0
			}
			baseline = full
		} else if c.AfterDomainPolicy.match(name) {
			return 0
		}
	}
	for i, h := range c.After {
		if h.DomainPolicy.use(name, baseline&(1<<i) != 0) {
			baseline |= 1 << i
		} else {
			baseline &^= 1 << i
		}
	}
	return baseline
}
func addDomainRoutes(c Config, p *hopRoutePlan) error {
	names := map[string]bool{"wayline-unmatched.invalid": true}
	policies := []DomainPolicy{c.AfterDomainPolicy}
	for _, h := range c.After {
		policies = append(policies, h.DomainPolicy)
	}
	hasRegex := false
	for _, policy := range policies {
		if policy.active() {
			for _, r := range policy.Rules {
				if (r.Regex || strings.Contains(r.Domain, "/") || net.ParseIP(r.Domain) != nil) && (r.Enabled == nil || *r.Enabled) {
					hasRegex = true
				}
			}
		}
	}
	for _, policy := range policies {
		for i, r := range policy.Rules {
			if r.Regex {
				continue
			}
			if r.Enabled != nil && !*r.Enabled {
				continue
			}
			d, _ := canonicalDomain(r.Domain)
			names[d] = true
			probe := fmt.Sprintf("wayline-probe-%d.%s", i, d)
			for _, other := range policies {
				for _, rule := range other.Rules {
					if probe == rule.Domain {
						probe = "x." + probe
					}
				}
			}
			names[probe] = true
		}
	}
	masks := map[uint8]bool{0: true, p.Full: true, p.Default: true}
	for _, mask := range p.Masks {
		masks[mask] = true
		for name := range names {
			masks[c.domainMask(name, mask)] = true
		}
	}
	if hasRegex {
		// Arbitrary regex intersections cannot be inferred from exact-name
		// probes. Build every potentially selected chain, never guess one.
		for _, baseline := range p.Masks {
			candidates := map[uint8]bool{baseline: true}
			if c.AfterDomainPolicy.active() {
				masks[0] = true
				if c.AfterDomainPolicy.Mode == "include" {
					candidates = map[uint8]bool{p.Full: true}
				}
			}
			for i, h := range c.After {
				if !h.DomainPolicy.active() {
					continue
				}
				next := map[uint8]bool{}
				for mask := range candidates {
					next[mask] = true
					next[mask&^(1<<i)] = true
					if h.DomainPolicy.Mode == "include" {
						next[mask|(1<<i)] = true
					}
				}
				candidates = next
			}
			for mask := range candidates {
				masks[mask] = true
			}
		}
	}
	if len(masks) > 32 {
		return errors.New("domain and app rules create more than 32 After chains; simplify the selections")
	}
	p.Masks = nil
	stages := map[uint8]bool{}
	managed := 0
	for mask := range masks {
		p.Masks = append(p.Masks, mask)
		for prefix := mask; prefix != 0; {
			i := 7
			for prefix&(1<<i) == 0 {
				i--
			}
			if !stages[prefix] {
				stages[prefix] = true
				if c.After[i].Type == "xray" {
					managed++
				}
			}
			prefix &^= 1 << i
		}
	}
	if managed > 32 {
		return errors.New("domain and app rules require more than 32 Xray stages; simplify the selections")
	}
	sort.Slice(p.Masks, func(i, j int) bool { return p.Masks[i] < p.Masks[j] })
	return nil
}

// DNS service labels (for example _kerberos._tcp) are not rule syntax, but
// must still resolve and follow their parent domain's subdomain policy.
func canonicalDNSName(value string) (string, error) {
	value = strings.ToLower(strings.TrimSuffix(value, "."))
	if len(value) == 0 || len(value) > 253 {
		return "", errors.New("invalid DNS name")
	}
	for _, label := range strings.Split(value, ".") {
		if len(label) == 0 || len(label) > 63 {
			return "", errors.New("invalid DNS label")
		}
		for _, c := range label {
			if c != '_' && c != '-' && !(c >= 'a' && c <= 'z') && !(c >= '0' && c <= '9') {
				return "", errors.New("invalid DNS name")
			}
		}
	}
	return value, nil
}
