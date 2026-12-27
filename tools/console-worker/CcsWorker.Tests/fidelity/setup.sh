#!/bin/bash
# Test only (CcsWorker.Tests): a disposable folder standing in for a console's root, where commands run with the console's own stock
# BusyBox 1.24.1 and hakchi's own module functions (b0000_defines, b0010_functions, b0030_package from the pinned hakchi.hmod, run by
# hakchi's BusyBox 1.29 and rsync), all ARM binaries under qemu-arm. Nothing here touches a device. Prints the folder.
set -e
QEMU="$HOME/.cache/ccs-sim/toolchain/deb/usr/bin/qemu-arm"
ROOTFS="${CCS_H0_ROOTFS:?set CCS_H0_ROOTFS to the extracted console root file system}"
INITRAMFS="${CCS_H0_INITRAMFS:?set CCS_H0_INITRAMFS to the extracted hakchi initramfs}"
HK=$INITRAMFS/hakchi/rootfs/etc/preinit.d
[ -x "$QEMU" ] && [ -f "$ROOTFS/bin/busybox" ] && [ -f "$INITRAMFS/bin/busybox" ] && [ -f "$HK/b0030_package" ] || { echo "unavailable" >&2; exit 3; }
SYS=/tmp/ccs-hksys
if [ ! -e $SYS/lib/ld-linux-armhf.so.3 ]; then rm -rf $SYS; mkdir -p $SYS; cp -r $INITRAMFS/lib32 $SYS/lib; for f in $SYS/lib/*.symlink; do ln -s "$(cat "$f")" "${f%.symlink}"; done; fi
STOCK=/tmp/ccs-stocksys   # the stock root's libraries, and /etc/mtab as on the console (df finds its mount point there)
if [ ! -e $STOCK/etc/mtab ]; then rm -rf $STOCK; mkdir -p $STOCK/etc; ln -s $ROOTFS/lib $STOCK/lib; ln -s /proc/mounts $STOCK/etc/mtab; fi
SIM=$(mktemp -d /tmp/ccsfid-XXXXXXXX)
mkdir -p $SIM/.bin $SIM/.hkbin $SIM/var/lib/hakchi/rootfs $SIM/etc/init.d $SIM/tmp
printf '#!/bin/sh\n# stock (stand-in)\nclover-mcp\n' > $SIM/etc/init.d/S81clover-mcp
for a in $("$QEMU" -L $STOCK $ROOTFS/bin/busybox --list); do
  printf '#!/bin/sh\nexec %s -L %s %s/bin/busybox %s "$@"\n' "$QEMU" "$STOCK" "$ROOTFS" "$a" > $SIM/.bin/$a; chmod 755 $SIM/.bin/$a
done
for a in $("$QEMU" -L $SYS $INITRAMFS/bin/busybox --list); do
  printf '#!/bin/sh\nexec %s -L %s %s/bin/busybox %s "$@"\n' "$QEMU" "$SYS" "$INITRAMFS" "$a" > $SIM/.hkbin/$a; chmod 755 $SIM/.hkbin/$a
done
printf '#!/bin/sh\nexec %s -L %s %s/bin/rsync "$@"\n' "$QEMU" "$SYS" "$INITRAMFS" > $SIM/.hkbin/rsync; chmod 755 $SIM/.hkbin/rsync
# the console's own lock program (the stock root's /usr/bin/flock, util-linux): its BusyBox has no flock of its own
[ -f "$ROOTFS/usr/bin/flock" ] || { echo "unavailable" >&2; exit 3; }
printf '#!/bin/sh\nexec %s -L %s %s/usr/bin/flock "$@"\n' "$QEMU" "$STOCK" "$ROOTFS" > $SIM/.bin/flock; chmod 755 $SIM/.bin/flock
# the console's "hakchi" command: like hakchi/rootfs/bin/hakchi it sources /etc/preinit and the preinit.d parts it needs, then calls the
# function by name; mountpoint and temppath put hakchi's own paths ($installpath, $rootfs) inside the folder
cat > $SIM/.bin/hakchi <<EOF
#!/bin/sh
exec $QEMU -L $SYS $INITRAMFS/bin/busybox ash -c 'PATH=$SIM/.hkbin; . $HK/../preinit; mountpoint=$SIM; . $HK/b0000_defines; temppath=$SIM/tmp; . $HK/b0010_functions; . $HK/b0030_package; "\$@"' hakchi "\$@"
EOF
chmod 755 $SIM/.bin/hakchi
# chattr -v N FILE and lsattr -v FILE: the console's data partition is ext4, whose files keep a generation number that these set and
# read; /tmp here keeps none (tmpfs), so these stand-ins keep it per file number in $SIM/.gen (a new file has its own number). With
# $SIM/.gen-refused present, chattr cannot set it, as on storage without generation numbers (BusyBox's chattr then only complains)
mkdir -p $SIM/.gen
cat > $SIM/.bin/chattr <<EOT
#!/bin/bash
[ "\$1" = -v ] && [ \$# -eq 3 ] || { echo "chattr stand-in: only -v N FILE" >&2; exit 1; }
i=\$(stat -c %i -- "\$3" 2>/dev/null) || { echo "chattr: can't stat '\$3'" >&2; exit 0; }
if [ -e $SIM/.gen-refused ]; then echo "chattr: setting version on \$3: Inappropriate ioctl for device" >&2; exit 0; fi
printf '%s\n' "\$2" > $SIM/.gen/\$i
EOT
cat > $SIM/.bin/lsattr <<EOT
#!/bin/bash
[ "\$1" = -v ] && [ \$# -eq 2 ] || { echo "lsattr stand-in: only -v FILE" >&2; exit 1; }
i=\$(stat -c %i -- "\$2" 2>/dev/null) || { echo "lsattr: reading \$2: No such file or directory" >&2; exit 1; }
if [ -f $SIM/.gen/\$i ]; then g=\$(cat $SIM/.gen/\$i); else g=\$(( (i * 2654435761 + 12345) % 4294967296 )); fi
printf '%5s --------------e---- %s\n' "\$g" "\$2"
EOT
chmod 755 $SIM/.bin/chattr $SIM/.bin/lsattr
# ls: the console's own, except that a file whose number $SIM/.owners lists ("NUMBER UID" lines) shows that owner in ls -n (a file of
# another owner on the console; only root is mapped here, so no other owner can be made)
cat > $SIM/.bin/ls <<EOT
#!/bin/bash
out=\$($QEMU -L $STOCK $ROOTFS/bin/busybox ls "\$@"); rc=\$?
if [ -s $SIM/.owners ]; then out=\$(printf '%s\n' "\$out" | /usr/bin/awk 'NR==FNR { o[\$1] = \$2; next } (\$1 in o) && NF >= 5 { \$4 = o[\$1] } { print }' $SIM/.owners -); fi
[ -n "\$out" ] && printf '%s\n' "\$out"
exit \$rc
EOT
chmod 755 $SIM/.bin/ls
echo $SIM
