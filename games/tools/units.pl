# Lists units in a battalion state dump: id, side, type, tile, strength, plan, why, last decision.
use strict; use JSON::PP;
local $/; open(my $f, '<', $ARGV[0]) or die; my $s = decode_json(<$f>);
my $c = $s->{components}; my $filter = $ARGV[1] // '';
for my $id (sort { $a <=> $b } keys %{$c->{Unit}}) {
  my $p = $c->{Plan}{$id}; my $m = $c->{Mind}{$id}; my $l = $c->{Logi}{$id};
  my $line = sprintf "#%-4d s%d %-6s tile %-5d str %5.1f sup %5.1f | %-12s %-14s %-40s | owner %d | %s :: %s", $id, $c->{Side}{$id}, $c->{Unit}{$id}, $c->{Tile}{$id}, $c->{Strength}{$id}, $c->{Supply}{$id}, $p->{Kind}, $p->{Node}, substr($p->{Why},0,40), $l->{Owner}, $m->{Trigger}, substr($m->{Chain},0,150);
  print "$line\n" if $line =~ /$filter/;
}
