# Vale Wardens · 雾钟谷

你是一个地方神。你可以给村庄定收粮或备柴的优先级，也可以请灰翼查看一个地方。居民会自行出门、工作和照顾彼此。一次从林里救人可能耽误采集，也可能让获救的人以后愿意停下手里的活，给灰翼搭把手。

**当前开发方向是宏观村务与个体事件。** 区域村庄 M1 已能离线运行五天。村庄、农田、森林和灰翼巢穴由耗时的旅程连起来。粮食和柴火面临实际消耗，受伤、路粮、互助和出行影响村庄结果。

从仓库根目录用 Bash 运行，需本机 .NET 8 SDK：

```bash
cd tools/Region
dotnet run -p:RestoreSources=. -- run --seed 4 --priority Balanced --trace
```

当前入口是终端，行动选择和物理结算由程序控制。可用 `--emotion` 试验灰翼如何根据亲历事件更新对某位居民的关切。此前 Unity 洪水场景作为可复现的历史实验保留。

[区域村庄玩法、规则与证据](docs/region-m1.md) · [可选关切模型与实测](docs/region-emotion.md) · [当前游戏设计](docs/game-design.md) · [历史洪水实验](docs/flood-watch-m1.md)
