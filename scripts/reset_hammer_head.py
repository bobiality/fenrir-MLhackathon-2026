"""Zero the hammer (discrete branch 0) head of an ML-Agents 1.1 checkpoint.

Keeps network_body, normalizer, continuous head and the critic ("Optimizer:critic")
untouched; drops only the Adam state ("Optimizer:value_optimizer") so the reset layer
does not inherit stale moments. mlagents logs "Failed to load for module
Optimizer:value_optimizer. Initializing" for it - that is expected.

usage: python -I reset_hammer_head.py <in checkpoint.pt> <out checkpoint.pt>
"""
import sys

import torch

src, dst = sys.argv[1], sys.argv[2]
d = torch.load(src, map_location="cpu")
print("top-level keys:", list(d.keys()))
pol = d["Policy"]
wk = "action_model._discrete_distribution.branches.0.weight"
bk = "action_model._discrete_distribution.branches.0.bias"
for k in (wk, bk):
    assert k in pol, f"missing {k}"
others = [k for k in pol if "_discrete_distribution" in k and k not in (wk, bk)]
assert not others, f"unexpected extra discrete params: {others}"
print("branch0 weight", tuple(pol[wk].shape), "bias before:", pol[bk].tolist(),
      "softmax(bias):", torch.softmax(pol[bk], 0).tolist())
before = {k: v.clone() for k, v in pol.items() if torch.is_tensor(v)}
pol[wk].zero_()
pol[bk].zero_()
changed = [k for k, v in pol.items() if torch.is_tensor(v) and not torch.equal(v, before[k])]
print("changed Policy tensors:", changed)
assert set(changed) <= {wk, bk}
for k in [k for k in d if k.startswith("Optimizer:") and k != "Optimizer:critic"]:
    print("dropping", k)
    del d[k]
assert "Optimizer:critic" in d, "critic (value head) must be kept"
torch.save(d, dst)
print("saved", dst, "keys:", list(d.keys()))
