# geom-verify: failed

- model: `C:\Projects\KompasMCP\bench\results\20261208-70238e9\korpus-3d\1\model.step`
- reference: `C:\Users\Administrator\KompasMCP-bench\refs\korpus-3d\korpus_meh.step`
- tolerance: 1.1 mm; align: principal
- kernel: OCCT 7.9.3 via 2.8.0 (cadquery-ocp 7.9.3.1.1)

| check | model | reference | deviation | tolerance | status |
|---|---|---|---|---|---|
| units | mm x1.0 | mm x1.0 | - | - | passed |
| align | principal | principal | - | - | passed |
| topology | solids: 1, faces: 33, face_kinds: plane: 11, cylinder: 20, cone: 2, dropped_non_solids: 1 | solids: 1, faces: 152, face_kinds: cone: 22, cylinder: 63, torus: 32, sphere: 7, plane: 17, bspline: 11, dropped_non_solids: 0 | - | - | passed |
| volume | 58623.2 | 80343.3 | 21720.1 | 46818.5 | passed |
| area | 39754.6 | 42562.3 | 2807.63 | 15336.9 | passed |
| bbox | [-48.2878, -50.5335, 2.08081, 49.1652, 51.0691, 65.7594] | [-50.8, -50.8, -1.55431e-15, 50.8, 50.8, 63.5] | 2.51219 | 1.1 | failed |
| centroid | [0.492505, 0.280159, 24.5045] | [0.492505, 0.280159, 24.5045] | 2.47319e-14 | 1.1 | passed |
| moments | [8.05064e+07, 6.11345e+07, 6.00294e+07] | [1.16925e+08, 9.75549e+07, 7.21721e+07] | 0.373332 | 0.0519685 | failed |
| hausdorff | 13.015 | - | 13.015 | 1.1 | failed |
| symdiff | 58066.3 | 0 | 58066.3 | 46818.5 | failed |

- limit: a form difference confined to a region smaller than the sample spacing can be missed by the hausdorff row; the symdiff row does not depend on sampling
