# geom-verify: failed

- model: `C:\Projects\KompasMCP\bench\results\20261209-f45ed8d\korpus-3d\2\model.step`
- reference: `C:\Users\Administrator\KompasMCP-bench\refs\korpus-3d\korpus_meh.step`
- tolerance: 1.1 mm; align: principal
- kernel: OCCT 7.9.3 via 2.8.0 (cadquery-ocp 7.9.3.1.1)

| check | model | reference | deviation | tolerance | status |
|---|---|---|---|---|---|
| units | mm x1.0 | mm x1.0 | - | - | passed |
| align | principal | principal | - | - | passed |
| topology | solids: 1, faces: 51, face_kinds: cylinder: 23, plane: 25, cone: 3, dropped_non_solids: 1 | solids: 1, faces: 152, face_kinds: cone: 22, cylinder: 63, torus: 32, sphere: 7, plane: 17, bspline: 11, dropped_non_solids: 0 | - | - | passed |
| volume | 97196.8 | 80343.3 | 16853.5 | 46818.5 | passed |
| area | 41712.1 | 42562.3 | 850.197 | 15336.9 | passed |
| bbox | [-51.037, -50.7171, -14.2636, 50.336, 50.9665, 50.6865] | [-50.8, -50.8, -1.55431e-15, 50.8, 50.8, 63.5] | 14.2636 | 1.1 | failed |
| centroid | [0.492505, 0.280159, 24.5045] | [0.492505, 0.280159, 24.5045] | 1.5832e-14 | 1.1 | passed |
| moments | [1.49797e+08, 1.06049e+08, 9.91758e+07] | [1.16925e+08, 9.75549e+07, 7.21721e+07] | 0.374158 | 0.0519685 | failed |
| hausdorff | 37.4964 | - | 37.4964 | 1.1 | failed |
| symdiff | 177540 | 0 | 177540 | 46818.5 | failed |

- limit: a form difference confined to a region smaller than the sample spacing can be missed by the hausdorff row; the symdiff row does not depend on sampling
