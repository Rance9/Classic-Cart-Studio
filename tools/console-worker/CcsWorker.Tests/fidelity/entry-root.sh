#!/bin/bash
# Test only (CcsWorker.Tests, category entry-root): a disposable stand-in for the root file system of an NES Classic prepared with
# hakchi, in which the worker's commands for Back Up Console's automatic start run with the console's own programs: the stock root (its
# BusyBox 1.24.1 sh and libraries), hakchi's root files and console functions (the hakchi initramfs's hakchi/rootfs, then the pinned
# Hakchi2 CE 3.9.3 hakchi.hmod's bin, lib and preinit.d over them, in the root and in /var/lib/hakchi/rootfs) and, for the programs the
# stock root lacks (grep, xargs, find, mountpoint), the hakchi initramfs's BusyBox 1.29. ARM programs run through qemu-arm, registered
# with binfmt_misc in a private user, mount and PID namespace of each command, which then enters the root with chroot: nothing outside
# the folder changes, and nothing here touches a device. The console's own kexec (/bin/kexec) is replaced by a stand-in that only
# records being run. QEMU is not a console: qemu-arm does not implement the kernel's kexec_load, so a real image load ends there.
#   entry-root.sh setup            makes the folder (prints it); exit 3: WSL tools or the console's files are not here
#   entry-root.sh run ROOT FILE    runs FILE with the console's /bin/sh inside ROOT (stdin passed on); for that one command:
#                                    ROOT/.knob-tmpfs     a memory file system of that size on /tmp/ccs (what was there copied in)
#                                    ROOT/.knob-noexec    /tmp mounted noexec
#                                    ROOT/.knob-await     taken by this command (removed as it starts); afterwards, up to 60 s
#                                                         for ROOT/.kexec-e (what the command started keeps running until then)
#   entry-root.sh teardown ROOT    removes the folder (and nothing else)
set -e
Q="$HOME/.cache/ccs-sim/toolchain/deb/usr/bin/qemu-arm"
HMOD_SHA=003994b46504959895f40b0b9e91b16951ef4a638feb6312314c8fc4fdbff592   # hakchi.hmod in Hakchi2 CE 3.9.3's basehmods.tar
case "$1" in
setup)
  ROOTFS="${CCS_H0_ROOTFS:-}"; INITRAMFS="${CCS_H0_INITRAMFS:-}"; BASE="${CCS_HAKCHI_BASEHMODS:-}"
  [ -x "$Q" ] && [ -f "$ROOTFS/bin/busybox" ] && [ -f "$INITRAMFS/bin/busybox" ] && [ -d "$INITRAMFS/hakchi/rootfs" ] && [ -f "$BASE" ] || { echo "unavailable" >&2; exit 3; }
  unshare -Ur true 2>/dev/null || { echo "unavailable: no user namespaces" >&2; exit 3; }
  # the root is built once into /tmp/ccs-entrybase (named by what it is made from), then copied for each run
  STAMP="$HMOD_SHA $(sha256sum "$ROOTFS/bin/busybox" "$INITRAMFS/bin/busybox" "$0" | cut -d' ' -f1 | tr '\n' ' ')"
  if [ ! -f /tmp/ccs-entrybase/.stamp ] || [ "$(cat /tmp/ccs-entrybase/.stamp)" != "$STAMP" ]; then
  rm -rf /tmp/ccs-entrybase
  T=$(mktemp -d /tmp/ccsent-t-XXXXXXXX)
  tar -xOf "$BASE" ./hakchi.hmod > "$T/hakchi.hmod"
  [ "$(sha256sum "$T/hakchi.hmod" | cut -d' ' -f1)" = "$HMOD_SHA" ] || { rm -rf "$T"; echo "unavailable: hakchi.hmod is not the pinned one" >&2; exit 3; }
  mkdir "$T/hmod" && tar -xzf "$T/hakchi.hmod" -C "$T/hmod" ./bin ./lib ./etc 2>/dev/null || tar -xzf "$T/hakchi.hmod" -C "$T/hmod" bin lib etc
  R="$T/root"; mkdir "$R"
  cp -a "$ROOTFS/." "$R/"
  # hakchi's root: the initramfs's hakchi/rootfs (.symlink files as the links they stand for), the hmod's bin, lib and preinit.d over it
  H="$R/var/lib/hakchi/rootfs"; mkdir -p "$H"
  (cd "$INITRAMFS/hakchi/rootfs" && find . -type d) | while read -r d; do mkdir -p "$H/$d"; done
  (cd "$INITRAMFS/hakchi/rootfs" && find . ! -type d) | while read -r f; do
    case "$f" in *.symlink) ln -s "$(cat "$INITRAMFS/hakchi/rootfs/$f")" "$H/${f%.symlink}";; *) cp -a "$INITRAMFS/hakchi/rootfs/$f" "$H/$f";; esac
  done
  for d in bin lib etc; do [ -d "$T/hmod/$d" ] && cp -a "$T/hmod/$d/." "$H/$d/"; done
  # hakchi's overmount: its files over the stock root's (folders merged)
  (cd "$H" && find . -type d) | while read -r d; do mkdir -p "$R/$d"; done
  (cd "$H" && find . ! -type d) | while read -r f; do rm -rf "$R/$f"; cp -a "$H/$f" "$R/$f"; done
  # the console's own kexec: a stand-in that records being run (the staged loader must be the one used)
  printf '#!/bin/sh\necho "$*" >> /.resident-kexec\nexit 1\n' > "$R/bin/kexec"; chmod 755 "$R/bin/kexec"
  # hakchi's BusyBox 1.29 for the programs the stock root does not have
  B="$R/usr/local/hakchi-bb"; mkdir -p "$B" "$R/usr/local/bin"; cp "$INITRAMFS/bin/busybox" "$B/busybox"; cp -r "$INITRAMFS/lib32" "$B/lib"
  for f in "$B"/lib/*.symlink; do [ -e "$f" ] && ln -s "$(cat "$f")" "${f%.symlink}" && rm -f "$f"; done
  for a in grep xargs find mountpoint; do
    [ -e "$R/bin/$a" ] || [ -e "$R/usr/bin/$a" ] || [ -e "$R/sbin/$a" ] || [ -e "$R/usr/sbin/$a" ] || {
      printf '#!/bin/sh\nexec /usr/local/hakchi-bb/lib/ld-linux-armhf.so.3 --library-path /usr/local/hakchi-bb/lib /usr/local/hakchi-bb/busybox %s "$@"\n' "$a" > "$R/usr/local/bin/$a"; chmod 755 "$R/usr/local/bin/$a"; }
  done
  # what the console's kernel shows: /proc (a plain folder here: ATAGS with a core and a 256 MB memory entry, the mounts, the memory
  # map), /sys's kexec and USB nodes; /dev's null, zero and urandom are the host's, bound for each command
  rm -rf "$R/proc" "$R/sys" "$R/tmp" "$R/var/squashfs"; mkdir -p "$R/proc" "$R/sys/kernel" "$R/sys/devices/sunxi_usb" "$R/sys/devices/virtual/android_usb/android0" "$R/tmp" "$R/dev" "$R/root"
  printf '\005\000\000\000\001\000\101\124\001\000\000\000\000\020\000\000\000\000\000\000\004\000\000\000\002\000\101\124\000\000\000\020\000\000\000\100\000\000\000\000\000\000\000\000' > "$R/proc/atags"
  printf 'rootfs / rootfs rw 0 0\ntmpfs /tmp tmpfs rw,relatime 0 0\n' > "$R/proc/mounts"
  printf '40000000-4fffffff : System RAM\n' > "$R/proc/iomem"
  printf '0\n' > "$R/sys/kernel/kexec_loaded"; printf '2\n' > "$R/sys/devices/sunxi_usb/usb_role"; printf '1\n' > "$R/sys/devices/virtual/android_usb/android0/enable"
  for d in null zero urandom; do rm -rf "$R/dev/$d"; : > "$R/dev/$d"; done
  # where hakchi's recovery command would look for another image when the one it is given is missing (hakchi's own kernel)
  for b in "$R/var/lib/hakchi/boot" "$R/var/lib/hakchi/rootfs/boot"; do mkdir -p "$b"; printf 'ANOTHER IMAGE (test decoy)\n' > "$b/boot.img"; done
  echo "$STAMP" > "$R/.stamp"; mv "$R" /tmp/ccs-entrybase; rm -rf "$T"
  fi
  R=$(mktemp -d /tmp/ccsent-XXXXXXXX)
  cp -a /tmp/ccs-entrybase/. "$R/"; rm -f "$R/.stamp"
  echo "$R"
  ;;
run)
  R="$2"; F="$3"; case "$R" in /tmp/ccsent-*) ;; *) echo "not an entry root" >&2; exit 125;; esac
  cp "$F" "$R/.cmd"
  exec unshare -Urmpf --mount-proc bash -c '
    R="$1"; Q="$2"; AWAIT=0; [ -f "$R/.knob-await" ] && { AWAIT=1; rm -f "$R/.knob-await"; }
    mount -t binfmt_misc binfmt_misc /proc/sys/fs/binfmt_misc 2>/dev/null || { echo "binfmt_misc unavailable" >&2; exit 124; }
    printf ":ccsarm:M::\\x7fELF\\x01\\x01\\x01\\x00\\x00\\x00\\x00\\x00\\x00\\x00\\x00\\x00\\x02\\x00\\x28\\x00:\\xff\\xff\\xff\\xff\\xff\\xff\\xff\\x00\\xff\\xff\\xff\\xff\\xff\\xff\\xff\\xff\\xfe\\xff\\xff\\xff:%s:F\n" "$Q" > /proc/sys/fs/binfmt_misc/register || exit 124
    for d in null zero urandom; do mount --bind "/dev/$d" "$R/dev/$d" || exit 124; done
    if [ -f "$R/.knob-tmpfs" ]; then mkdir -p "$R/tmp/ccs" && rm -rf "$R/.ccs-was" && cp -a "$R/tmp/ccs" "$R/.ccs-was" && mount -t tmpfs -o "size=$(cat "$R/.knob-tmpfs")" tmpfs "$R/tmp/ccs" && cp -a "$R/.ccs-was/." "$R/tmp/ccs/" && rm -rf "$R/.ccs-was" || exit 124; fi
    if [ -f "$R/.knob-noexec" ]; then mount --bind "$R/tmp" "$R/tmp" && mount -o remount,bind,noexec "$R/tmp" || exit 124; fi
    env -i PATH=/usr/local/bin:/usr/bin:/bin:/usr/sbin:/sbin HOME=/root chroot "$R" /bin/sh /.cmd; rc=$?
    if [ $AWAIT = 1 ]; then i=0; while [ ! -e "$R/.kexec-e" ] && [ $i -lt 600 ]; do sleep 0.1; i=$((i+1)); done; fi
    exit $rc
  ' entry-root "$R" "$Q"
  ;;
teardown)
  case "$2" in /tmp/ccsent-*) rm -rf -- "$2";; *) echo "not an entry root" >&2; exit 125;; esac
  ;;
*) echo "setup | run ROOT FILE | teardown ROOT" >&2; exit 2;;
esac
