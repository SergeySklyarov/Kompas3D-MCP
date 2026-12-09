# geom-verify: failed

- model: `C:\Projects\KompasMCP\bench\results\20261209-f45ed8d\korpus-3d\1\model.step`
- reference: `C:\Users\Administrator\KompasMCP-bench\refs\korpus-3d\korpus_meh.step`
- tolerance: 1.1 mm; align: principal
- kernel: OCCT 7.9.3 via 2.8.0 (cadquery-ocp 7.9.3.1.1)

| check | model | reference | deviation | tolerance | status |
|---|---|---|---|---|---|
| units | mm x1.0 | mm x1.0 | - | - | passed |
| align | principal | principal | - | - | passed |
| topology | solids: 1, faces: 330, face_kinds: plane: 186, cylinder: 34, cone: 110, dropped_non_solids: 1 | solids: 1, faces: 152, face_kinds: cone: 22, cylinder: 63, torus: 32, sphere: 7, plane: 17, bspline: 11, dropped_non_solids: 0 | - | - | passed |
| volume | 89291.4 | 80343.3 | 8948.14 | 46818.5 | passed |
| area | 45454.1 | 42562.3 | 2891.87 | 15336.9 | passed |
| bbox | [-51.0851, -50.8807, -1.91317, 50.5672, 50.7303, 62.085] | [-50.8, -50.8, -1.55431e-15, 50.8, 50.8, 63.5] | 1.91317 | 1.1 | failed |
| centroid | [0.492505, 0.280159, 24.5045] | [0.492505, 0.280159, 24.5045] | 1.02058e-14 | 1.1 | passed |
| moments | [1.31722e+08, 1.13106e+08, 7.83157e+07] | [1.16925e+08, 9.75549e+07, 7.21721e+07] | 0.159412 | 0.0519685 | failed |
| hausdorff | 6.38141 | - | 6.38141 | 1.1 | failed |
| symdiff | 169635 | 0 | 169635 | 46818.5 | failed |

- limit: a form difference confined to a region smaller than the sample spacing can be missed by the hausdorff row; the symdiff row does not depend on sampling
