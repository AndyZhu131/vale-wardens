# Vale Wardens · 雾钟谷

你是一个地方神。你可以给村庄定收粮或备柴的优先级，投入粮柴修粮仓或炉火，也可以请灰翼查看一个地方。居民会自行出门、工作和照顾彼此。一次从林里救人可能耽误采集，也可能让获救的人以后愿意停下手里的活，给灰翼搭把手。

**当前可玩版本是十二日村务季。** 在第一波寒潮前备好粮柴，并选择怎样投入有限的物资与工时。通过账本核对晚餐、供暖、库存和工程进度，带着储备度过最后三晚。村庄、农田、森林和灰翼巢穴由耗时的旅程连起来。

从仓库根目录用 Bash 运行，需本机 .NET 8 SDK：

```bash
cd tools/Region
dotnet run -p:RestoreSources=. -- play --seed 4
```

输入 `day` 推进到晚餐。用 `status`、`tasks` 和 `ledger` 查看存货、任务认领和结算。可以用 `build`、`produce`、`research` 和 `care` 公布任务，居民自行决定是否认领。五日版继续使用 `run`，旧十二日规则使用 `run --season`，既有记录可用 `replay` 查阅。

[十二日玩法与对照结果](docs/village-season.md) · [当前游戏设计](docs/game-design.md) · [五日区域实验](docs/region-m1.md) · [可选关切模型与实测](docs/region-emotion.md) · [历史洪水实验](docs/flood-watch-m1.md)
