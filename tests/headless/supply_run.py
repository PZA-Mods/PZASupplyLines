#!/usr/bin/env python3
# PZA's Supply Lines for Meitou: headless proof runner. Author: PZA. Licence: GPLv3 or later.
# Run with `python -I` (standard library only). Reuses PZAMeitouSlowMo's headless guard, mirror, lock and agent channel.
#
#   supply_run.py start [--meitou 0.25.0] [--seed 1]   take the Meitou lock, mirror Kenshi with PZASupplyLines, start NEW game headless
#   supply_run.py c <channel command...>               send one agent-channel command and print JSON reply
#   supply_run.py stop                                 quit the game, verify guard, release lock
import json
import os
import shutil
import struct
import subprocess
import sys
import time
from pathlib import Path

HERE = Path(__file__).resolve().parent
REPO = HERE.parent.parent
sys.path.insert(0, str(REPO.parent / "PZAMeitouSlowMo" / "tests" / "headless"))   # the shared headless harness, next to this repo
import slowmo_run as h  # noqa: E402

h.OUT = REPO / "tests" / "out" / "headless"
h.STATE = h.OUT / "current.json"
h.HOLDER = "pza-supplylines-proof"
STAGED = REPO / "mod" / "out" / "PZASupplyLines"
DUSTLIFE_REPO = REPO.parent / "DustlifeMeitou"                       # Dustlife for Meitou, next to this repo
DUSTLIFE_BUILD = DUSTLIFE_REPO / "Dustlife" / "bin" / "Release" / "net11.0"


def empty_mod_bytes(author: str, desc: str) -> bytes:
    ab = author.encode("utf-8")
    db = desc.encode("utf-8")
    return (
        struct.pack("<III", 16, 1, len(ab)) + ab
        + struct.pack("<I", len(db)) + db
        + struct.pack("<IIII", 0, 0, 0, 0)
    )


def mirror(with_dustlife: bool = False):
    m = h.OUT / "kenshi-mirror"
    m.mkdir(parents=True, exist_ok=True)
    cfg = m / "settings.cfg"
    if cfg.exists() and cfg.stat().st_nlink > 1:
        cfg.unlink()
    lines = [l for l in (h.KENSHI / "settings.cfg").read_text(encoding="utf-8", errors="replace").splitlines() if not l.startswith("Auto save=")]
    cfg.write_text("\n".join(["Auto save=0"] + lines) + "\n", encoding="utf-8")
    for e in h.KENSHI.iterdir():
        if e.name.lower() in ("mods", "settings.cfg"):
            continue
        d = m / e.name
        if d.exists() or d.is_symlink():
            continue
        if e.is_dir():
            r = subprocess.run(["cmd", "/d", "/c", "mklink", "/J", str(d), str(e)], capture_output=True, text=True)
            if r.returncode:
                sys.exit(f"junction {d}: {r.stdout}{r.stderr}")
        else:
            os.link(e, d)
    mods = m / "mods"
    mods.mkdir(exist_ok=True)
    sl = mods / "PZASupplyLines"
    if sl.exists():
        old = h.OUT / "mirror-old" / f"PZASupplyLines-{time.strftime('%Y%m%d-%H%M%S')}"
        old.parent.mkdir(parents=True, exist_ok=True)
        shutil.move(str(sl), str(old))
    sl.mkdir()
    # the staged folder as it ships (mod/build.ps1 writes it, the data mod with the stolen route included)
    for f in sorted(STAGED.iterdir()):
        shutil.copy2(f, sl / f.name)
    listed = ["PZASupplyLines.mod"]
    if with_dustlife:
        dl = mods / "Dustlife"
        if dl.exists():
            old = h.OUT / "mirror-old" / f"Dustlife-{time.strftime('%Y%m%d-%H%M%S')}"
            old.parent.mkdir(parents=True, exist_ok=True)
            shutil.move(str(dl), str(old))
        dl.mkdir()
        for f in ("Dustlife.dll", "meitou.json"):
            shutil.copy2(DUSTLIFE_BUILD / f, dl / f)
        if (DUSTLIFE_REPO / "LICENSE").exists():
            shutil.copy2(DUSTLIFE_REPO / "LICENSE", dl / "LICENSE")
        (dl / "Dustlife.mod").write_bytes(empty_mod_bytes("PZA", "Dustlife for Meitou (code mod pza.dustlife). GPLv3."))
        listed.append("Dustlife.mod")
    return m, listed


def cmd_start(args):
    version = args[args.index("--meitou") + 1] if "--meitou" in args else "0.25.0"
    seed = args[args.index("--seed") + 1] if "--seed" in args else "1"
    with_dustlife = "--with-dustlife" in args
    busy = h.running("kenshi_x64.exe")
    if busy:
        sys.exit(f"refused: {', '.join(busy)} running")
    if not h.lock("take", f"Supply Lines headless proof on Meitou {version} (new game, mirror, nothing installed)"):
        sys.exit("refused: the Meitou lock was not taken")
    p = None
    try:
        run = h.OUT / time.strftime("run-%Y%m%d-%H%M%S")
        for sub in ("ctl", "profile", "tmp"):
            (run / sub).mkdir(parents=True, exist_ok=True)
        game = h.stage(version)
        m, listed = mirror(with_dustlife=with_dustlife)
        (run / "profile" / "meitou.user.json").write_text(json.dumps(h.PROFILE, indent=1), encoding="utf-8")
        # From Meitou 0.25 on the game keeps its settings, saves and caches in its DATA folder, not the working folder: without
        # MEITOU_DATA_DIR a headless run reads and WRITES the player's real %LOCALAPPDATA%\Meitou (seen 2026-12-21). Caches are kept there
        # between runs; the settings start afresh each time. Older Meitou reads the working folder's file above.
        data_dir = h.OUT / "meitou-data"
        data_dir.mkdir(parents=True, exist_ok=True)
        (data_dir / "meitou.user.json").write_text(json.dumps(h.PROFILE, indent=1), encoding="utf-8")
        (run / "mods.cfg").write_text("\n".join(listed) + "\n", encoding="utf-8")
        (run / "guard-before.json").write_text(json.dumps(h.snapshot()), encoding="utf-8")
        h.keep_user_files(run)
        render = ["--upscaler", "off", "--render-scale", "1", "--no-gi", "--low-end", "--no-foliage", "--texture-quality", "4", "--seed", seed]  # light: the memory guard closed a full one at 8.6 GB
        cmd = [str(game / "MeitouClient.exe"), "--new-game", "Wanderer", "--headless", "--size", "960x540", *render,
               "--cache-root", str(h.OUT / "cache"), "--mods-cfg", str(run / "mods.cfg"), "--control-dir", str(run / "ctl")]
        env = dict(os.environ, MEITOU_DATA_DIR=str(data_dir), KENSHI_PATH=str(m), TEMP=str(run / "tmp"), TMP=str(run / "tmp"))
        for k in ("MEITOU_CONTROL_DIR", "MEITOU_MODS_CFG", "MEITOU_HEADLESS", "DOTNET_STARTUP_HOOKS"):
            env.pop(k, None)
        h.log("mods: " + ", ".join(listed))
        h.log("launch: " + subprocess.list2cmdline(cmd))
        p = subprocess.Popen(cmd, cwd=str(run / "profile"), env=env, stdout=open(run / "stdout.txt", "w"), stderr=subprocess.STDOUT,
                             creationflags=subprocess.CREATE_NEW_PROCESS_GROUP)
        h.lock_attach(p.pid)
        h.STATE.write_text(json.dumps({"run": str(run), "pid": p.pid, "version": version, "game": str(game), "carry": 0.0, "started": time.strftime("%Y-%m-%dT%H:%M:%S")}), encoding="utf-8")
        t0 = time.time()
        while time.time() - t0 < 600:
            if p.poll() is not None:
                sys.exit(f"the game exited ({p.returncode}); see {run}")
            try:
                st = h.send(run, "state", timeout=10)
                if st.get("ok") and st.get("data", {}).get("player"):
                    h.log(f"world after {time.time() - t0:.0f} s: run {run}, pid {p.pid}")
                    return
            except (TimeoutError, ValueError):
                pass
            time.sleep(2)
        sys.exit("no world in 10 minutes")
    except BaseException:
        if p is None or p.poll() is not None:
            h.lock("release")
        raise


def main():
    if len(sys.argv) < 2:
        sys.exit("usage: start [--meitou 0.25.0] | c ... | stop")
    a, rest = sys.argv[1], sys.argv[2:]
    if a == "start":
        cmd_start(rest)
    elif a == "stop":
        h.cmd_stop(rest)
    elif a == "c":
        h.user_playing_guard()
        print(json.dumps(h.send(h.current()["run"], " ".join(rest), timeout=300)))
    else:
        sys.exit("unknown command " + a)


if __name__ == "__main__":
    main()
