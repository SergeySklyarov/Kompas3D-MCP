# geom-verify: failed

- model: `C:\Projects\KompasMCP\bench\results\20261208-a6761d9\korpus-3d\1\model.step`
- reference: `C:\Users\Administrator\KompasMCP-bench\refs\korpus-3d\korpus_meh.step`
- tolerance: 1.1 mm; align: principal
- kernel: OCCT 7.9.3 via 2.8.0 (cadquery-ocp 7.9.3.1.1)

| check | model | reference | deviation | tolerance | status |
|---|---|---|---|---|---|
| units | mm x1.0 | mm x1.0 | - | - | passed |
| align | principal | principal | - | - | passed |
| topology | solids: 1, faces: 84, face_kinds: cylinder: 21, plane: 11, cone: 52, dropped_non_solids: 1 | solids: 1, faces: 152, face_kinds: cone: 22, cylinder: 63, torus: 32, sphere: 7, plane: 17, bspline: 11, dropped_non_solids: 0 | - | - | passed |
| volume | 58207.7 | 80343.3 | 22135.6 | 46818.5 | passed |
| area | 39110.9 | 42562.3 | 3451.38 | 15336.9 | passed |
| bbox | [-48.2874, -50.5335, 3.92795, 49.1708, 51.0704, 67.6072] | [-50.8, -50.8, -1.55431e-15, 50.8, 50.8, 63.5] | 4.10718 | 1.1 | failed |
| centroid | [0.492505, 0.280159, 24.5045] | [0.492505, 0.280159, 24.5045] | 1.29045e-14 | 1.1 | passed |
| moments | [8.28808e+07, 6.22957e+07, 6.08248e+07] | [1.16925e+08, 9.75549e+07, 7.21721e+07] | 0.361429 | 0.0519685 | failed |
| hausdorff | 13.015 | - | 13.015 | 1.1 | failed |
| symdiff | 74488.8 | 0 | 74488.8 | 46818.5 | failed |

- limit: a form difference confined to a region smaller than the sample spacing can be missed by the hausdorff row; the symdiff row does not depend on sampling
