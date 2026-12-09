# geom-verify: failed

- model: `C:\Projects\KompasMCP\bench\results\20261209-af04da2\korpus-3d\2\model.step`
- reference: `C:\Users\Administrator\KompasMCP-bench\refs\korpus-3d\korpus_meh.step`
- tolerance: 1.1 mm; align: principal
- kernel: OCCT 7.9.3 via 2.8.0 (cadquery-ocp 7.9.3.1.1)

| check | model | reference | deviation | tolerance | status |
|---|---|---|---|---|---|
| units | mm x1.0 | mm x1.0 | - | - | passed |
| align | principal | principal | - | - | passed |
| topology | solids: 1, faces: 94, face_kinds: plane: 56, cylinder: 23, torus: 13, cone: 2, dropped_non_solids: 1 | solids: 1, faces: 152, face_kinds: cone: 22, cylinder: 63, torus: 32, sphere: 7, plane: 17, bspline: 11, dropped_non_solids: 0 | - | - | passed |
| volume | 86841.7 | 80343.3 | 6498.49 | 46818.5 | passed |
| area | 45473.7 | 42562.3 | 2911.48 | 15336.9 | passed |
| bbox | [-50.5346, -50.6078, 0.580144, 51.0805, 50.9956, 64.3315] | [-50.8, -50.8, -1.55431e-15, 50.8, 50.8, 63.5] | 0.831453 | 1.1 | passed |
| centroid | [0.492505, 0.280159, 24.5045] | [0.492505, 0.280159, 24.5045] | 2.46189e-14 | 1.1 | passed |
| moments | [1.28637e+08, 1.07742e+08, 7.335e+07] | [1.16925e+08, 9.75549e+07, 7.21721e+07] | 0.104428 | 0.0519685 | failed |
| hausdorff | 6.30045 | - | 6.30045 | 1.1 | failed |
| symdiff | 25483.4 | 0 | 25483.4 | 46818.5 | passed |

- limit: a form difference confined to a region smaller than the sample spacing can be missed by the hausdorff row; the symdiff row does not depend on sampling
