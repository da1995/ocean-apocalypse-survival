using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Aqua.Core
{
    /// <summary>
    /// Chinese display text for the existing S0/S1/S2 identifiers. Only renderers use this adapter:
    /// service errors, inventory IDs, recipes and save payloads retain their original contracts.
    /// </summary>
    public static class AquaPlayerText
    {
        private static readonly Dictionary<string, string> Names = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "wood", "木材" }, { "plastic", "塑料" }, { "metal", "金属" }, { "fiber", "纤维" },
            { "canned_food", "罐头食品" }, { "polluted_water", "污染水" }, { "clean_water", "净化水" },
            { "medkit_basic", "基础医疗包" }, { "medkit_herbal", "草药医疗包" }, { "hook", "抓钩" }, { "basic_tool", "基础工具" },
            { "enemy_scrap", "敌人废料" }, { "ammo", "弹药" }, { "ammo_pack", "弹药包" }, { "raincoat", "雨衣" },
            { "raft", "木筏" }, { "purifier_basic", "净水器" }, { "workbench_basic", "工作台" },
            { "storage_basic", "储物箱" }, { "clean_water_batch", "净化水" }, { "scrap_metal", "废料回收" },
            { "ammo_pack_electrical", "强化弹药包" }, { "alloy_reclaim", "合金回收" },
            { "campfire", "火堆" }, { "mutant_shark", "变异鲨鱼" }, { "ambusher", "两栖伏击体" },
            { "enemy_shark", "变异鲨鱼" }, { "enemy_ambusher", "两栖伏击体" },
            { "mangrove_herb", "红树林药草" }, { "copper_wire", "铜线束" },
            { "battery_cell", "电池单元" }, { "alloy_plate", "合金板" },
            { "blueprint_fragment", "蓝图碎片" },
            { "seed_potato", "土豆种子" }, { "seed_carrot", "胡萝卜种子" }, { "seed_bean", "海风豆种子" }, { "seed_salt_herb", "盐地香草种子" },
            { "crop_potato", "耐盐土豆" }, { "crop_carrot", "短根胡萝卜" }, { "crop_bean", "海风豆" }, { "crop_salt_herb", "盐地香草" },
            { "food_roast_potato", "烤土豆" }, { "food_vegetable_soup", "蔬菜汤" }, { "food_bean_soup", "豆汤" }, { "food_herb_stew", "香草炖菜" },
            { "facility_purifier_basic", "净水器" }, { "facility_workbench_basic", "工作台" },
            { "facility_storage_basic", "储物箱" }, { "recovery_crate", "回收箱" },
            { "salvage_ammo", "弹药箱" }, { "salvage_medkit", "医疗箱" },
            { "danger_boat", "半沉废船（危险打捞点）" }, { "pistol", "手枪" }, { "player", "幸存者" },
            { "sea", "海面" }, { "interaction", "交互点" }, { "buoy", "浮标" }, { "blocker", "障碍物" }
        };

        private static readonly Dictionary<string, string> Messages = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "HP", "生命" }, { "s", "秒" }, { "OK", "已完成" },
            { "Initializing", "正在初始化" }, { "Boot", "正在启动" }, { "Title", "标题界面" },
            { "Loading", "正在加载" }, { "Gameplay", "游戏中" }, { "PauseMenu", "已暂停" }, { "Error", "发生错误" },
            { "TestScene", "操作测试海域" }, { "S1Gameplay", "浅滩生存海域" },
            { "Unknown", "未连接" }, { "KeyboardMouse", "键盘与鼠标" }, { "Gamepad", "手柄" },
            { "Clear", "晴天" }, { "Warning", "暴雨将至" }, { "Rain", "暴雨" },
            { "Move", "移动" }, { "Aim", "瞄准" }, { "Interact", "交互" }, { "PrimaryAction", "主要操作" },
            { "Dodge", "闪避" }, { "Inventory", "背包" }, { "Build", "建造" }, { "BuildRotate", "旋转建造模块" },
            { "BuildNext", "切换建造模块" }, { "BuildRemove", "拆除模块" }, { "Pause", "暂停" },
            { "Weapon", "武器" }, { "UseFood", "使用食物" }, { "UseWater", "使用饮水" }, { "UseMedicine", "使用药品" },
            { "Night", "夜晚" }, { "Day", "白天" }, { "Morning", "清晨" }, { "Dusk", "黄昏" },
            { "hp", "生命" }, { "hunger", "饥饿" }, { "thirst", "口渴" }, { "stamina", "耐力" },
            { "temperature", "体温" }, { "weight", "负重" }, { "facility", "设施" }, { "item", "物品" },
            { "recipe", "配方" }, { "S1_LOAD", "读取" }, { "S1_SAVE", "保存" },
            { "enemy", "敌人攻击" }, { "survival", "饥渴过度" }, { "cold", "严重失温" },
            { "s0.test.interaction", "测试交互点" },
            { "INPUT_IGNORED_STATE", "当前状态无法操作" }, { "FOCUS_LOST", "游戏窗口失去焦点" },
            { "TARGET_NONE", "没有可交互目标" }, { "TARGET_OUT_OF_RANGE", "目标太远，请靠近" },
            { "TARGET_UNAVAILABLE", "目标暂不可用" }, { "SCENE_LOAD_FAILED", "场景加载失败" },
            { "SAVE_REJECTED", "存档操作未完成，原存档已保留" }, { "SAVE_CORRUPT", "存档损坏" },
            { "SAVE_VERSION_UNSUPPORTED", "存档版本不兼容" },
            { "S1_ITEM_UNKNOWN", "无法识别该物品" }, { "S1_ITEM_QUANTITY_INVALID", "物品数量无效" },
            { "S1_ITEM_INSUFFICIENT", "物品数量不足" }, { "S1_STACK_LIMIT", "该物品堆叠已满" },
            { "S1_INVENTORY_FULL", "背包负重已满，请存放或丢弃物品" },
            { "S1_INVENTORY_SLOTS_FULL", "物品种类格已满，请存放或丢弃物品" }, { "S1_SLOT_CAPACITY_INVALID", "格数扩展无效" },
            { "S1_ITEM_NOT_USABLE", "该物品不能直接使用" }, { "S1_POLLUTED_WATER_UNSAFE", "污染水不能饮用，请先净化" },
            { "S1_TRANSFER_TARGET_INVALID", "存取目标不可用" }, { "S1_INVENTORY_ENTRIES_MISSING", "背包数据缺失" },
            { "S1_INVENTORY_ENTRY_INVALID", "背包物品数据无效" }, { "S1_INVENTORY_DUPLICATE_ITEM", "背包物品重复" },
            { "S1_PRODUCTION_BUSY", "设施正在生产，请等待完成" }, { "S1_PRODUCTION_READY", "生产完成，等待领取" },
            { "S1_RECIPE_MISSING", "配方不可用" }, { "S1_FACILITY_EXISTS", "该设施已建造" },
            { "S1_INVALID_ANCHOR", "建造位置不可用，请返回木筏" }, { "S1_FACILITY_OUT_OF_RANGE", "请靠近所需设施" },
            { "S1_TOOL_EXISTS", "已持有基础工具" }, { "S1_TARGET_BUSY", "正在打捞，请稍候" },
            { "S1_ORIGIN_INVALID", "打捞位置不可用" }, { "S1_INVALID_DIRECTION", "请先指向漂浮物" },
            { "S1_TARGET_OUT_OF_RANGE", "瞄准方向没有可打捞物，请靠近并瞄准" },
            { "S1_CONFIG_ERROR", "游戏配置加载失败" }, { "S2_CONFIG_ERROR", "天气与战斗配置加载失败" },
            { "S1_SAVE_REJECTED", "存档操作未完成，原存档已保留" }, { "S1_SAVE_CORRUPT", "存档损坏" },
            { "S1_SAVE_MISSING", "没有找到存档" }, { "S1_SAVE_VERSION_UNSUPPORTED", "存档版本不兼容" },
            { "save.ok", "保存成功" }, { "save.valid", "存档有效" }, { "load.ok", "读取成功" },
            { "load.ok.migrated", "旧版存档读取成功，已兼容更新" }, { "load.recovered.backup", "已从备份恢复存档" },
            { "salvage.cooldowns.reset", "打捞冷却已重置" }, { "save.missing", "没有找到存档" },
            { "save.write", "无法写入存档" }, { "save.write.failed", "无法写入存档" },
            { "save.read", "无法读取存档" }, { "save.read.failed", "无法读取存档" },
            { "save.path.invalid", "存档路径无效" }, { "save.envelope.invalid", "存档格式损坏" },
            { "save.checksum.invalid", "存档完整性校验失败" }, { "save.version", "存档版本不兼容" },
            { "save.version.unsupported", "存档版本不兼容" }, { "save.config.unavailable", "游戏配置尚未就绪" },
            { "save.config.invalid", "游戏配置无效" }, { "save.runtime.unavailable", "游戏状态尚未就绪" },
            { "save.runtime.invalid", "存档运行时间无效" }, { "save.requiredField.missing", "存档缺少必要数据" },
            { "save.fields", "存档缺少必要数据" }, { "save.identity", "存档身份数据无效" },
            { "save.scene", "存档海域无效" }, { "save.scene.invalid", "存档海域无效" },
            { "save.vector.missing", "存档缺少位置数据" }, { "save.position.invalid", "存档位置无效" },
            { "save.position.outOfBounds", "存档位置超出海域范围" }, { "save.bounds", "存档位置超出海域范围" },
            { "save.facing", "存档朝向无效" }, { "save.facing.invalid", "存档朝向无效" },
            { "save.production", "存档生产状态无效" }, { "save.vitals.numeric", "存档生存状态无效" },
            { "save.entries", "存档物品列表无效" }, { "save.numeric", "存档数值无效" },
            { "save.inventory", "存档背包数据无效" }, { "save.references", "存档设施或物品数据无效" },
            { "save.recovery", "存档回收箱数据无效" }, { "save.recovery.mismatch", "存档回收物资不一致" },
            { "save.night", "存档昼夜状态无效" }, { "save.salvage", "存档打捞状态无效" },
            { "save.storage", "存档仓储数据无效" }, { "save.temperature", "存档体温无效" },
            { "save.weather", "存档天气无效" }, { "save.weapon", "存档武器状态无效" },
            { "IOException", "文件读写错误" }, { "UnauthorizedAccessException", "没有文件访问权限" },
            { "ArgumentException", "数据格式无效" }, { "ArgumentNullException", "必要数据缺失" },
            { "InvalidOperationException", "当前状态不允许此操作" }, { "NullReferenceException", "必要对象尚未就绪" }
        };

        // Match whole identifiers, so "metal" never corrupts "scrap_metal" or a future item ID.
        private static readonly Regex TokenPattern = new Regex(@"[A-Za-z][A-Za-z0-9_.]*", RegexOptions.CultureInvariant);
        private static readonly Dictionary<string, string> DisplayCache = new Dictionary<string, string>(StringComparer.Ordinal);

        public static string PrewarmGlyphs => string.Join("", Names.Values) + string.Join("", Messages.Values) + "海上末日孤单浮城保存读取成功";

        public static string ItemName(string id) => id != null && Names.TryGetValue(id, out var name) ? name : "未知物品";

        public static string Localize(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            if (DisplayCache.TryGetValue(value, out var cached)) return cached;
            var prepared = value.Replace("AQUA APOCALYPSE", "海上末日：孤单浮城")
                .Replace("Aqua Apocalypse", "海上末日：孤单浮城")
                .Replace("S1_LOAD OK", "读取成功").Replace("LOAD OK", "读取成功").Replace("SAVE OK", "保存成功");
            var result = TokenPattern.Replace(prepared, match =>
            {
                if (Names.TryGetValue(match.Value, out var name)) return name;
                return Messages.TryGetValue(match.Value, out var message) ? message : match.Value;
            });
            // Dynamic numbers (time, HP, quantities) must not grow a session-long cache.
            if (DisplayCache.Count >= 512) DisplayCache.Clear();
            DisplayCache[value] = result;
            return result;
        }
    }
}
