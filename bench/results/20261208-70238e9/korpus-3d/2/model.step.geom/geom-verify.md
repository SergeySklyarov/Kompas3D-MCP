# geom-verify: failed

- model: `C:\Projects\KompasMCP\bench\results\20261208-70238e9\korpus-3d\2\model.step`
- reference: `C:\Users\Administrator\KompasMCP-bench\refs\korpus-3d\korpus_meh.step`
- tolerance: 1.1 mm; align: principal
- kernel: OCCT 7.9.3 via 2.8.0 (cadquery-ocp 7.9.3.1.1)

| check | model | reference | deviation | tolerance | status |
|---|---|---|---|---|---|
| units | mm x1.0 | mm x1.0 | - | - | passed |
| align | principal | principal | - | - | passed |
| topology | solids: 1, faces: 62, face_kinds: plane: 37, cylinder: 23, cone: 2, dropped_non_solids: 1 | solids: 1, faces: 152, face_kinds: cone: 22, cylinder: 63, torus: 32, sphere: 7, plane: 17, bspline: 11, dropped_non_solids: 0 | - | - | passed |
| volume | 85424.5 | 80343.3 | 5081.29 | 46818.5 | passed |
| area | 46594.4 | 42562.3 | 4032.08 | 15336.9 | passed |
| bbox | [-50.3852, -50.5378, -1.49667, 51.2258, 51.0648, 62.1851] | [-50.8, -50.8, -1.55431e-15, 50.8, 50.8, 63.5] | 1.49667 | 1.1 | failed |
| centroid | [0.492505, 0.280159, 24.5045] | [0.492505, 0.280159, 24.5045] | 1.13787e-14 | 1.1 | passed |
| moments | [1.24445e+08, 1.07185e+08, 7.05234e+07] | [1.16925e+08, 9.75549e+07, 7.21721e+07] | 0.098711 | 0.0519685 | failed |
| hausdorff | 6.72134 | - | 6.72134 | 1.1 | failed |
| symdiff | 54570.4 | 0 | 54570.4 | 46818.5 | failed |

- limit: a form difference confined to a region smaller than the sample spacing can be missed by the hausdorff row; the symdiff row does not depend on sampling
