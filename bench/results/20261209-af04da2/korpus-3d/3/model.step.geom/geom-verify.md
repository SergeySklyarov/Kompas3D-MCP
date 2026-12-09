# geom-verify: failed

- model: `C:\Projects\KompasMCP\bench\results\20261209-af04da2\korpus-3d\3\model.step`
- reference: `C:\Users\Administrator\KompasMCP-bench\refs\korpus-3d\korpus_meh.step`
- tolerance: 1.1 mm; align: principal
- kernel: OCCT 7.9.3 via 2.8.0 (cadquery-ocp 7.9.3.1.1)

| check | model | reference | deviation | tolerance | status |
|---|---|---|---|---|---|
| units | mm x1.0 | mm x1.0 | - | - | passed |
| align | principal | principal | - | - | passed |
| topology | solids: 1, faces: 52, face_kinds: plane: 30, cylinder: 22, dropped_non_solids: 0 | solids: 1, faces: 152, face_kinds: cone: 22, cylinder: 63, torus: 32, sphere: 7, plane: 17, bspline: 11, dropped_non_solids: 0 | - | - | passed |
| volume | 164657 | 80343.3 | 84314.1 | 46818.5 | failed |
| area | 43933.7 | 42562.3 | 1371.46 | 15336.9 | passed |
| bbox | [-50.3192, -52.1388, -2.73695, 51.3488, 49.5577, 62.0334] | [-50.8, -50.8, -1.55431e-15, 50.8, 50.8, 63.5] | 2.73695 | 1.1 | failed |
| centroid | [0.492505, 0.280159, 24.5045] | [0.492505, 0.280159, 24.5045] | 7.4476e-16 | 1.1 | passed |
| moments | [2.72576e+08, 2.12542e+08, 1.42733e+08] | [1.16925e+08, 9.75549e+07, 7.21721e+07] | 1.33121 | 0.0519685 | failed |
| hausdorff | 14.4126 | - | 14.4126 | 1.1 | failed |
| symdiff | 117581 | 0 | 117581 | 46818.5 | failed |

- limit: a form difference confined to a region smaller than the sample spacing can be missed by the hausdorff row; the symdiff row does not depend on sampling
