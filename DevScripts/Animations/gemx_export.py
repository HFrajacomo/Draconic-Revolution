"""
Turns a GEM-X Body Motion result (motion.pt) into a plain .npz that Blender can read without PyTorch.

Run it with the Python of the GEM-X install (it needs torch, gem and py-soma-x):
	<gem-x>/.venv/Scripts/python.exe gemx_export.py motion.pt take.npz --soma-assets <gem-x>/assets/soma

The .npz holds, in SOMA's world space (metres, Y up):
	fps            30, the rate GEM-X normalises every video to
	names          the 78 public SOMA joint names (index 0 is the Root)
	parents        parent index of each joint (-1 for the Root)
	world          (T, 78, 4, 4) world transform of every joint in every frame
	zero           (78, 4, 4) world transforms of the same body with every joint rotation at zero (the calibration pose)
	contacts       (T, 6) static-contact logits GEM-X predicted (positive = planted), when the result has them

See README.md for the whole pipeline.
"""
import argparse
import sys

import numpy as np
import torch


def find_params(result):
	for key in ('pred_soma_params_global',):
		if key in result:
			return result[key]
	raise SystemExit('The result has no pred_soma_params_global: run gem-infer motion-video first')


def main():
	ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
	ap.add_argument('motion', help='motion.pt written by gem-infer motion-video')
	ap.add_argument('out', help='.npz to write')
	ap.add_argument('--soma-assets', required=True, help='the assets/soma folder of the GEM-X install')
	ap.add_argument('--device', default='cuda' if torch.cuda.is_available() else 'cpu')
	args = ap.parse_args()

	from gem.common.soma import SomaFixedGs1BodyAdapter, SomaRuntimeConfig

	result = torch.load(args.motion, map_location='cpu', weights_only=False)
	params = find_params(result)
	length = params['global_orient'].shape[1]

	adapter = SomaFixedGs1BodyAdapter(SomaRuntimeConfig(
		data_root=args.soma_assets, device=args.device, lod='mid', apply_correctives=False,
		enable_procedural_transforms=True, procedural_reference='runtime'))
	adapter.to(device=args.device, dtype=torch.float32)

	def run(values):
		with torch.inference_mode(), torch.autocast(args.device, enabled=False):
			out = adapter(**{k: v.to(args.device, torch.float32) for k, v in values.items()},
				pose2rot=True, apply_correctives=False, return_joints_only=True, repose_to_bind_pose=True)
		return out['transforms'].detach().cpu().numpy()

	def static(name, start, stop):
		value = params[name]
		return value[:, None].expand(-1, stop - start, -1) if value.ndim == 2 else value[:, start:stop]

	chunks = []
	for start in range(0, length, 64):
		stop = min(start + 64, length)
		values = {name: params[name][:, start:stop] for name in ('global_orient', 'body_pose', 'transl')}
		values['identity_coeffs'] = static('identity_coeffs', start, stop)
		values['scale_params'] = static('scale_params', start, stop)
		chunks.append(run(values)[0])
	world = np.concatenate(chunks, axis=0).astype(np.float32)

	# Calibration pose: the same body with every rotation and the translation at zero
	zero_values = {name: torch.zeros_like(params[name][:, :1]) for name in ('global_orient', 'body_pose', 'transl')}
	zero_values['identity_coeffs'] = static('identity_coeffs', 0, 1)
	zero_values['scale_params'] = static('scale_params', 0, 1)
	zero = run(zero_values)[0, 0].astype(np.float32)

	runtime = adapter.runtime
	names = np.array(runtime.public_joint_names)
	parents = runtime.public_rig_view().joint_parent_ids.detach().cpu().numpy().astype(np.int32) \
		if hasattr(runtime, 'public_rig_view') else np.full(len(names), -2, np.int32)

	out = {'fps': np.float32(30.0), 'names': names, 'parents': parents, 'world': world, 'zero': zero}
	logits = result.get('static_conf_logits')
	if isinstance(logits, torch.Tensor):
		out['contacts'] = logits.detach().cpu().numpy().reshape(length, -1).astype(np.float32)

	np.savez_compressed(args.out, **out)
	print('wrote %s: %d frames, %d joints' % (args.out, length, world.shape[1]))


if __name__ == '__main__':
	sys.exit(main())
