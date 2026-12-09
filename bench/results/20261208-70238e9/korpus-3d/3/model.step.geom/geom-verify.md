# geom-verify: failed

- model: `C:\Projects\KompasMCP\bench\results\20261208-70238e9\korpus-3d\3\model.step`
- reference: `C:\Users\Administrator\KompasMCP-bench\refs\korpus-3d\korpus_meh.step`
- tolerance: 1.1 mm; align: principal
- kernel: OCCT 7.9.3 via 2.8.0 (cadquery-ocp 7.9.3.1.1)

| check | model | reference | deviation | tolerance | status |
|---|---|---|---|---|---|
| units | mm x1.0 | mm x1.0 | - | - | passed |
| align | principal | principal | - | - | passed |
| topology | solids: 1, faces: 180, face_kinds: cylinder: 21, plane: 34, cone: 125, dropped_non_solids: 1 | solids: 1, faces: 152, face_kinds: cone: 22, cylinder: 63, torus: 32, sphere: 7, plane: 17, bspline: 11, dropped_non_solids: 0 | - | - | passed |
| volume | 78723.7 | 80343.3 | 1619.51 | 46818.5 | passed |
| area | 44283.5 | 42562.3 | 1721.2 | 15336.9 | passed |
| bbox | [-50.295, -52.2487, -14.0881, 51.3144, 49.3964, 50.2837] | [-50.8, -50.8, -1.55431e-15, 50.8, 50.8, 63.5] | 14.0881 | 1.1 | failed |
| centroid | [0.492505, 0.280159, 24.5045] | [0.492505, 0.280159, 24.5045] | 3.28966e-14 | 1.1 | passed |
| moments | [1.15592e+08, 9.82887e+07, 6.9453e+07] | [1.16925e+08, 9.75549e+07, 7.21721e+07] | 0.0376748 | 0.0519685 | passed |
| hausdorff | 35.9985 | - | 35.9985 | 1.1 | failed |
| symdiff | 101444 | 0 | 101444 | 46818.5 | failed |

- limit: a form difference confined to a region smaller than the sample spacing can be missed by the hausdorff row; the symdiff row does not depend on sampling
