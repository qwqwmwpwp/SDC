# 预制体与数据文件目录规范

`Assets/PrefabsAndData` 存放可复用的预制体和项目随包提供的配置数据。按功能归档，相关预制体和配置可以放在一起。

| 文件类别 | 存放内容 | 示例 |
| --- | --- | --- |
| 预制体 | 已组装组件、配置引用，可直接放入场景或实例化的对象 | `Door.prefab` |
| 数据文件 | ScriptableObject 配置实例，以及功能读取的 JSON、CSV 等配置文件 | `DoorSettings.asset`、`DoorTypes.csv` |

- 预制体按对象命名，数据文件按描述的对象和用途命名。多个预制体共用一组参数时，引用同一份配置。
- 预制体引用 `Assets/Art` 中的素材和 `Assets/Code` 中的组件。ScriptableObject 的 C# 类型定义同样归入代码目录。
- 移动或重命名资源时保留原有 `.meta`。修改预制体共用的配置前，核对受影响的引用方。
