# tsilindr-selfbuild
Заготовка образца «Цилиндр»: `tsilindr_build.py <прогон> <хост>` и `tsilindr_draw.py <прогон> <хост> <модель>`.
`kdrive.py` - дословная копия драйвера `../korpus-selfbuild/kdrive.py`; каждый вызов пишется в `calls.jsonl` каталога прогона.
Результаты - в `<прогон>/out/`: сборка пишет `model.step` и `tsilindr.m3d`, чертёж - `tsilindr.cdw`.
Геометрию и чертёж строит техлид; заготовки задают только вход, выход и журнал.
