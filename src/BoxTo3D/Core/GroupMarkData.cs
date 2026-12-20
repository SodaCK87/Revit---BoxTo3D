using System;
using System.Collections.Generic;
using System.Globalization;

namespace BoxTo3D.Core
{
    /// <summary>
    /// 對照圖紙的組別標記：寫在每張 3D 視圖（role＝view）與組標題文字（role＝title）上，給 v0.5 管理與 P03 探針讀。
    /// 欄位全部存字串：Extensible Storage 的數值欄位要帶單位規格，Dynamo 的 CPython3 讀泛型 Get 也是字串最單純。
    /// </summary>
    public sealed class GroupMarkData
    {
        public const string RoleView = "view";
        public const string RoleTitle = "title";

        /// <summary>寫在對照圖紙本身：認得出是外掛建的圖紙。組別欄位留空字串。</summary>
        public const string RoleSheet = "sheet";

        public bool IsSheet => Role == RoleSheet;

        public static GroupMarkData ForSheet(string creator, string created) =>
            new GroupMarkData(string.Empty, 0, created, creator, string.Empty, 0, RoleSheet);

        // 欄位名稱同時是 Extensible Storage 的 field 名稱，只能英數與底線
        public const string FieldGroupId = "group_id";
        public const string FieldGroupIndex = "group_index";
        public const string FieldCreated = "created";
        public const string FieldCreator = "creator";
        public const string FieldLevel = "level";
        public const string FieldOffsetMm = "offset_mm";
        public const string FieldRole = "role";

        public static readonly string[] FieldNames =
        {
            FieldGroupId, FieldGroupIndex, FieldCreated, FieldCreator, FieldLevel, FieldOffsetMm, FieldRole,
        };

        public string GroupId { get; }
        public int GroupIndex { get; }
        public string Created { get; }
        public string Creator { get; }
        public string Level { get; }
        public double OffsetMm { get; }
        public string Role { get; }

        public GroupMarkData(string groupId, int groupIndex, string created, string creator, string level, double offsetMm, string role)
        {
            GroupId = groupId ?? string.Empty;
            GroupIndex = groupIndex;
            Created = created ?? string.Empty;
            Creator = creator ?? string.Empty;
            Level = level ?? string.Empty;
            OffsetMm = offsetMm;
            Role = role ?? string.Empty;
        }

        public GroupMarkData WithRole(string role, string level) =>
            new GroupMarkData(GroupId, GroupIndex, Created, Creator, level, OffsetMm, role);

        public Dictionary<string, string> ToFields() => new Dictionary<string, string>
        {
            [FieldGroupId] = GroupId,
            [FieldGroupIndex] = IsSheet ? string.Empty : GroupIndex.ToString(CultureInfo.InvariantCulture),
            [FieldCreated] = Created,
            [FieldCreator] = Creator,
            [FieldLevel] = Level,
            [FieldOffsetMm] = IsSheet ? string.Empty : OffsetMm.ToString("R", CultureInfo.InvariantCulture),
            [FieldRole] = Role,
        };

        /// <summary>讀回；圖紙標記照收，其餘沒有 group_id 或組序號不是整數時回 null（別人改壞的或不是我們的）。</summary>
        public static GroupMarkData FromFields(Func<string, string> get)
        {
            if (get == null)
                throw new ArgumentNullException(nameof(get));
            if (get(FieldRole) == RoleSheet)
                return ForSheet(get(FieldCreator), get(FieldCreated));
            var id = get(FieldGroupId);
            if (string.IsNullOrEmpty(id))
                return null;
            if (!int.TryParse(get(FieldGroupIndex), NumberStyles.Integer, CultureInfo.InvariantCulture, out var index))
                return null;
            double.TryParse(get(FieldOffsetMm), NumberStyles.Float, CultureInfo.InvariantCulture, out var offset);
            return new GroupMarkData(id, index, get(FieldCreated), get(FieldCreator), get(FieldLevel), offset, get(FieldRole));
        }
    }
}
