using System;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using BoxTo3D.Core;

namespace BoxTo3D
{
    /// <summary>
    /// 組別標記的 Extensible Storage 讀寫。Schema 的 GUID 寫死：欄位一旦發佈就不能改，
    /// 要加減欄位就換新 GUID 並把名稱的版號加一（舊 schema 照讀）。
    /// 讀寫權限 Public，讓 v0.5 的管理視窗與 Dynamo 探針都讀得到。
    /// </summary>
    internal static class GroupMark
    {
        public static readonly Guid SchemaGuid = new Guid("686f4516-6ef8-4676-81ab-cfcfe00afd37");
        public const string SchemaName = "BoxTo3D_CompareGroup_v1";

        /// <summary>要在交易裡呼叫（第一次會建立 schema）。</summary>
        public static Schema GetOrCreateSchema()
        {
            var schema = Schema.Lookup(SchemaGuid);
            if (schema != null)
                return schema;
            var b = new SchemaBuilder(SchemaGuid);
            b.SetSchemaName(SchemaName);
            b.SetReadAccessLevel(AccessLevel.Public);
            b.SetWriteAccessLevel(AccessLevel.Public);
            // 不設 VendorId：讀寫都是 Public 時用不到，而 Revit 2025.5 拒收當時的 "BX3"（ArgumentException，見 BXT-001）
            b.SetDocumentation("BoxTo3D 對照圖紙的組別標記（一次拖框＝一組）。");
            foreach (var name in GroupMarkData.FieldNames)
                b.AddSimpleField(name, typeof(string));
            return b.Finish();
        }

        public static void Write(Element element, GroupMarkData data)
        {
            var schema = GetOrCreateSchema();
            var entity = new Entity(schema);
            foreach (var kv in data.ToFields())
                entity.Set(kv.Key, kv.Value);
            element.SetEntity(entity);
        }

        /// <summary>沒有標記（或 schema 還沒建過）回 null。</summary>
        public static GroupMarkData Read(Element element)
        {
            var schema = Schema.Lookup(SchemaGuid);
            if (schema == null)
                return null;
            var entity = element.GetEntity(schema);
            if (entity == null || !entity.IsValid())
                return null;
            return GroupMarkData.FromFields(name => entity.Get<string>(name));
        }
    }
}
