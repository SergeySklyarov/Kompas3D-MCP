# geom-verify: failed

- model: `C:\Projects\KompasMCP\bench\results\20261209-af04da2\korpus-3d\1\model.step`
- reference: `C:\Users\Administrator\KompasMCP-bench\refs\korpus-3d\korpus_meh.step`
- tolerance: 1.1 mm; align: principal
- kernel: OCCT 7.9.3 via 2.8.0 (cadquery-ocp 7.9.3.1.1)

| check | model | reference | deviation | tolerance | status |
|---|---|---|---|---|---|
| units | mm x1.0 | mm x1.0 | - | - | passed |
| align | principal | principal | - | - | passed |
| topology | solids: 2, faces: 115, face_kinds: plane: 96, cylinder: 19, dropped_non_solids: 0 | solids: 1, faces: 152, face_kinds: cone: 22, cylinder: 63, torus: 32, sphere: 7, plane: 17, bspline: 11, dropped_non_solids: 0 | solid count differs | - | failed |
| volume | 87924.4 | 80343.3 | 7581.19 | 46818.5 | passed |
| area | 43925.5 | 42562.3 | 1363.24 | 15336.9 | passed |
| bbox | [-50.3872, -50.5383, -2.15496, 51.2315, 51.0661, 61.5236] | [-50.8, -50.8, -1.55431e-15, 50.8, 50.8, 63.5] | 2.15496 | 1.1 | failed |
| centroid | [0.492505, 0.280159, 24.5045] | [0.492505, 0.280159, 24.5045] | 1.44501e-14 | 1.1 | passed |
| moments | [1.35477e+08, 1.0805e+08, 8.59789e+07] | [1.16925e+08, 9.75549e+07, 7.21721e+07] | 0.191304 | 0.0519685 | failed |
| hausdorff | 8.32468 | - | 8.32468 | 1.1 | failed |
| symdiff | 96335.9 | 0 | 96335.9 | 46818.5 | failed |

- limit: a form difference confined to a region smaller than the sample spacing can be missed by the hausdorff row; the symdiff row does not depend on sampling
