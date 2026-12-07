"""Extract the reviewed general checkpoint only. Run from a Studio checkout inside the workspace."""
import hashlib
import json
from pathlib import Path

root = Path(__file__).resolve().parents[1]
# the nearest folder above the checkout that holds the shared SDKs, at any checkout depth
workspace = next((p for p in root.parents if (p / "SDKs/CatgirlGraphEngine").is_dir()), None)
if workspace is None:
    raise FileNotFoundError("SDKs/CatgirlGraphEngine was not found above " + str(root))
source = workspace / ".local/Pilot/v4/Judge/accepted.jsonl"
data = source.read_bytes()
sha = hashlib.sha256(data).hexdigest()
if sha != "f841e46e4c9efa33d001314e73b557b4b51b6e0b30f8ef747c8b4a3fbe099b08":
    raise ValueError("Review any new table before updating this checkpoint")
graph = (workspace / "SDKs/CatgirlGraphEngine/catalogs/2.5.2/graph.json").read_bytes()
if hashlib.sha256(graph).hexdigest() != "f78e0f5957de25d7d0e1db4fe3afce15b13a9954b5dc0b50c0d81b76e06ca614":
    raise ValueError("Unexpected graph revision")
edges = []
for line in data.splitlines():
    row = json.loads(line)
    if row["status"] != "rated" or "guard" in row or not -1 <= row["weight"] <= 1:
        raise ValueError("Unexpected rating")
    edges.append({k: row[k] for k in ("scope", "from", "to", "weight")})
names = {e[k] for e in edges for k in ("from", "to")}
fields = {d["name"]: {c["sourceId"]: c["vertex"] for c in d["choices"] if c["vertex"] in names}
          for d in json.loads(graph)["dimensions"]}
checkpoint = dict(revision="v4-" + sha, catalogRef="sha256:a910cbc66238b0e4b7bda8e8320a3f7bd7a78934edbba78e98dc6f7d50b44d1c",
                  fields={k: v for k, v in fields.items() if v}, edges=edges)
(root / "data/weights-v4.json").write_bytes((json.dumps(checkpoint, separators=(",", ":"))+"\n").encode())
