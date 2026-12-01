# Splits a bundle into Ripple fragments: each "//// Name" line starts the file Name.cs in the target directory.
use strict;
my ($bundle, $dir) = @ARGV;
open(my $in, '<:raw', $bundle) or die "$bundle: $!";
my ($out, $n) = (undef, 0);
while (my $line = <$in>) {
    if ($line =~ m{^//// (\S+)\s*$}) {
        close $out if $out;
        open($out, '>:raw', "$dir/$1.cs") or die "$1: $!";
        $n++;
        next;
    }
    print $out $line if $out;
}
close $out if $out;
print "$n fragment(s)\n";
