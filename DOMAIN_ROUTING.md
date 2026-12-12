# Domain routing

Open **Connection domains** to configure the whole connection. Open **After-chain domains** for all After hops, or select an After hop and open **Domains** for that individual hop.

- **Off (keep rules)** preserves the list without applying it.
- **Bypass listed sites** skips the selected scope for matching domains. At connection scope this uses the physical connection, bypassing the VPN and all hops, including DNS. At After scope the main VPN and remaining hops stay in place.
- **Use only for listed sites** uses the selected scope only for matching named destinations. At connection scope other named destinations use the physical connection; at After scope they skip those After hops.

Every rule has an enable checkbox and an **Include subdomains** option. An exact `university.example` rule does not match `library.university.example` unless that option is selected. Subdomains also include the exact name and never match lookalikes such as `notuniversity.example` or `university.example.other`. Enter names without URLs, paths, ports or wildcards. The editors convert international names to IDNA (`xn--`) form.

Connection domain decisions take priority over the app's VPN selection. After domain decisions take priority over After app selection. An After-chain domain restriction applies to the whole After chain before individual-hop domain policies. Domain settings are saved per profile and copied with duplicated combinations. When no domain policy has enabled entries, the previous routing and DNS behavior is retained.

Before hops establish a shared VPN transport. They cannot be skipped for an individual destination inside that tunnel; use a connection bypass or an After-hop rule instead.

## Regular expressions

Enable **Regular expression** when adding or editing a rule. The pattern matches the **whole hostname**, ignores case, and uses the portable RE2 subset. For example, `(?:.*\.)?example\.(?:edu|ac)` matches `example.edu`, `library.example.edu` and `example.ac`, while excluding lookalike domains. The subdomains checkbox applies only to literal rules; for regex, include subdomains explicitly in the expression.

Use ASCII or IDNA (`xn--`) names. Patterns are limited to 1024 characters; repetition counts are limited to 1000. Lookarounds, backreferences and inline flags are unsupported. Matching uses Go's linear-time regular-expression engine. Disabled rules stay saved. All existing scope, app-priority and DNS behavior also applies to regex rules.

Linux CLI: `wayline domains MyProfile --mode exclude --add '(?:.*\.)?example\.edu' --regex`. Use `--edit N --domain PATTERN --regex` to change a rule, or `--literal` to return to a domain rule. Complex independent After-hop rules can require too many simultaneous chains; the existing 32-chain limit still applies.

## DNS and shared addresses

In VPN mode, Wayline intercepts ordinary DNS through the tunnel and returns separate virtual IPv4/IPv6 addresses for individual hostnames. The engine restores the original hostname before choosing a connection path. Two sites sharing a real CDN/server address therefore keep separate policies. A/AAAA answers are virtualized after successful resolution; negative answers are retained. HTTPS/SVCB hints are suppressed so address hints do not circumvent this separation.

Matching connection bypasses resolve through direct DNS and connect physically. Empty direct DNS settings use physical-network bootstrap DNS when available, otherwise `1.1.1.1`. You may supply IPv4 or IPv6 DNS server addresses. Failure of direct DNS does not cause a retry through the VPN. DNS for explicit After-hop decisions follows the selected remaining chain. Existing external local proxy providers keep raw VPN DNS to avoid resolving through themselves.

The private `domain-leases-v1.jsonl` journal is shared by profiles in the app data directory. Addresses are never recycled, and leases survive reconnects and restarts. Do not copy it into a release or delete it while clients retain virtual DNS answers. Unknown virtual addresses and invalid journals are rejected rather than sent to an unrelated destination.

## Hostname visibility and IPv6

Apps should use Wayline's system DNS, or supply hostnames to its HTTP/SOCKS proxy. Encrypted DNS inside an application, a previously cached real IP, literal-IP connections and hostnames hidden inside an existing multiplexed connection may not expose a hostname to Wayline. These destinations retain their existing app/chain route; Wayline does not guess bypasses from a shared real IP. Reconnect or refresh the application's DNS cache after first enabling domain routing. Domain rules affect new connections, not streams already open.

Direct bypass supports IPv4 and IPv6, including UDP. The Fortinet PPP transport itself remains IPv4-only; domain routing does not add native IPv6 support to that tunnel. Proxy-chain UDP restrictions continue to apply to non-bypassed traffic.

## Linux CLI

```sh
wayline domains MyProfile --scope connection --mode exclude --add university.example --subdomains
wayline domains MyProfile --scope after:1 --mode exclude --add library.example
wayline domains MyProfile --scope connection --disable 1
wayline domains MyProfile --scope connection --edit 1 --domain campus.example --exact
wayline domains MyProfile --scope connection --remove 1
wayline domains MyProfile --scope connection
```

Scopes are `connection`, `after` (the whole After chain), or `after:N` (one-based hop). `--mode all` disables a policy without removing entries. `--enable N` re-enables an entry. Use `--direct-dns ADDRESS ...` for custom physical DNS servers. The GUI exposes the same settings.

## IP addresses and CIDR ranges

Literal rules also accept IPv4, IPv6 and CIDR ranges, such as `203.0.113.8`, `203.0.113.0/24`, `2001:db8::8`, or `2001:db8::/32`. They share the include/exclude, scope and enable controls. Subdomains apply only to hostname rules. An IP rule intentionally affects all connections addressed to the matching real IP, including unrelated sites sharing it. Hostnames represented by Wayline DNS leases keep hostname identity and use hostname rules; use domain rules for those sites. IP rules do not reverse-map shared IPs to domains. IPv6 availability and proxy UDP restrictions still depend on the chosen route.

## Switching device VPN profiles

Settings offer **Refuse connection** (default), **Switch automatically**, or **Ask before switching**. A switch stops only the current device-VPN session, waits for its cleanup, and starts the requested profile. Independent proxy sessions remain connected. Windows tray switching asks in a separate confirmation without restoring the main app window. Cancelling leaves the current connection in place. If the new connection fails, the old one remains disconnected; use Connect to retry.
