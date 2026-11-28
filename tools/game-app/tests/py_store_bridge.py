"""Test-only bridge: Classic Cart Studio's real save store (tools/companion/ccs_save_store.py) for one data folder, driven one JSON line at a
time over standard input and output, so the shared saved-games model (ccs-saves.js) can be checked over that store from node --test. Not part
of any product. Bytes travel as base64.
  python -I -B py_store_bridge.py <tools/companion folder> <data folder> [<files>,<bytes>]   (smaller store bounds, for tests)
  {"id": 1, "op": "list"} | {"op": "limits"} | {"op": "get", "p"} | {"op": "apply", "job": {"op", "p", "to", "bytes"}} | {"op": "fault", "k", "mode"}
  | {"op": "lockState", "p"}
Part of Classic Cart Studio: GNU GPL v3 or later."""
import base64, json, sys

sys.path.insert(0, sys.argv[1])
import ccs_save_store as S   # noqa: E402

lim = None
if len(sys.argv) > 3: f, b = sys.argv[3].split(","); lim = {"files": int(f), "bytes": int(b)}
store = S.CcsSaveStore(S.anchor(sys.argv[2], "This app's data folder"), limits=lim) if lim else S.for_studio_data(sys.argv[2])
fault = {"k": 0, "mode": "before", "n": 0}

def apply(job):
    j = dict(job)
    if "bytes" in j and j["bytes"] is not None: j["bytes"] = base64.b64decode(j["bytes"])
    fault["n"] += 1
    if fault["k"] and fault["n"] == fault["k"]:
        if fault["mode"] == "after": store.apply(j)
        raise S.StoreError("power lost", "write")
    return store.apply(j)

try:
  for line in sys.stdin:
      if not line.strip(): continue
      req = json.loads(line); out = {"id": req.get("id")}
      try:
          op = req.get("op")
          if op == "list": out["value"] = [{"path": p, "size": n} for p, n in store.list()]
          elif op == "limits": out["value"] = store.limits()
          elif op == "get":
              b = store.get(req["p"]); out["value"] = None if b is None else base64.b64encode(b).decode("ascii")
          elif op == "apply": out["value"] = apply(req["job"])
          elif op == "fault": fault.update(k=int(req["k"]), mode=req.get("mode", "before"), n=0); out["value"] = True
          elif op == "lockState": out["value"] = store.lock_state(req["p"])
          else: raise S.StoreError("Not a bridge request.")
          out["ok"] = True
      except S.StoreError as e: out.update(ok=False, why=e.ccs_why, code=e.code)
      except Exception as e: out.update(ok=False, why=f"{type(e).__name__}: {e}", code="bridge")
      sys.stdout.write(json.dumps(out) + "\n"); sys.stdout.flush()
finally:
    store.close()   # every native lock the store took is let go
