# Summarises a battalion state dump: time, economy, units by side and type, recent events.
use strict; use JSON::PP;
local $/; open(my $f, '<', $ARGV[0]) or die; my $s = decode_json(<$f>);
my $g = $s->{globals}; my $c = $s->{components};
printf "frame %d  sim time %.1f  winner %d\n", $s->{frame}, $g->{SimTime}, $g->{Winner};
my $i = 0; for my $e (@{$g->{Economy}}) { printf "side %d: supply %.0f prod %.0f kills %d losses %d caps %d\n", $i++, $e->{Supply}, $e->{Prod}, $e->{Kills}, $e->{Losses}, $e->{Caps}; }
my %n; for my $id (keys %{$c->{Unit}}) { my $sd = $c->{Side}{$id}; $n{"$sd $c->{Unit}{$id}"}++; }
print join("  ", map { "$_:$n{$_}" } sort keys %n), "\n";
my %plans; for my $id (keys %{$c->{Plan}}) { $plans{$c->{Plan}{$id}{Kind}}++; } print "plans: ", join(" ", map {"$_=$plans{$_}"} sort keys %plans), "\n";
my $own = join("", map { $_ < 0 ? "." : $_ } @{$g->{Owner}}); my %o; $o{$_}++ for grep { $_ >= 0 } @{$g->{Owner}}; print "owned hexes: ", join(" ", map {"$_=$o{$_}"} sort keys %o), "\n";
print "bodies: ", scalar(keys %{$c->{Body} // {}}), "\n";
my $k = 0; for my $ev (@{$g->{Events}}) { print "  $ev\n"; last if ++$k >= ($ARGV[1] // 15); }
