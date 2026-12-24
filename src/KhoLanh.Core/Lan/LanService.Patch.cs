using System.Text.Json.Nodes;
using KhoLanh.Core.Modules;

namespace KhoLanh.Core.Lan;

/// <summary>1.331: phần «gói dòng» (proto 2) của <see cref="LanService"/> — máy chủ trả / ghép gói; máy con biết máy chủ hiểu gói hay không.</summary>
public sealed partial class LanService
{
    /// <summary>Phiên bản giao thức dữ liệu. 2 = hiểu «gói dòng» (read: hv / hh → same | patch; changes: patch; write: wp; sync: dp). Máy cũ không gửi / không hiểu → luôn cả bảng.</summary>
    public const int ProtoRows = 2;
    private volatile int _serverProto = 1;
    /// <summary>Thử nghiệm: máy này giả làm «bản cũ» (không báo proto, không trả / nhận gói dòng).</summary>
    internal bool NoPatches { get; set; }
    private long _patchesIn, _patchFallbacks;
    /// <summary>Số lần ghép gói dòng thành công khi nhận thay đổi / số lần phải xin lại cả bảng — dành cho kiểm tra.</summary>
    internal long PatchesIn => Interlocked.Read(ref _patchesIn);
    internal long PatchFallbacks => Interlocked.Read(ref _patchFallbacks);
    internal long PatchesServed => Interlocked.Read(ref _patchesServed);
    private long _patchesServed;

    private bool ClientPx(JsonObject req) => !NoPatches && (req["px"]?.GetValue<int>() ?? 1) >= ProtoRows;

    /// <summary>read: máy con báo bản đang có (hv + băm) → «không đổi» hoặc gói dòng; null = trả cả bảng.</summary>
    private JsonObject? ReadPatch(JsonObject req, string db, string sheet, string json, long v)
    {
        if (!ClientPx(req) || req["hv"] is not JsonNode hvn || json.Length < RowPatch.MinChars) return null;
        var hv = hvn.GetValue<long>(); var hh = req["hh"]?.ToString() ?? "";
        var cur = RowPatch.RowsOf(json); if (cur is null) return null;
        var ch = RowPatch.Hash(cur);
        if (hv == v && hh == ch) { Interlocked.Increment(ref _patchesServed); return new JsonObject { ["ok"] = true, ["same"] = true, ["v"] = v }; }
        var old = RowPatch.RowsOf(hv == v ? null : _store.DataAtOrBefore(db, sheet, hv));
        if (old is null || RowPatch.Hash(old) != hh || RowPatch.Make(old, cur) is not { } ops) return null;
        Interlocked.Increment(ref _patchesServed);
        return new JsonObject { ["ok"] = true, ["v"] = v, ["patch"] = new JsonObject { ["bh"] = hh, ["dh"] = ch, ["ops"] = ops } };
    }

    /// <summary>changes: bảng lớn đổi → gói dòng so với bản của máy con ở mốc <paramref name="since"/> thay cho cả bảng.</summary>
    // 1.488: «tải lại toàn bộ» (máy chủ mở lại / đổi nhiệm kỳ) — máy con gửi kèm số phiên bản + mã băm từng bảng đang có; máy chủ chỉ gửi bảng KHÁC (gói dòng
    // nếu còn bản cũ để so). So theo nội dung nên đúng cả khi máy chủ vừa phục hồi từ sao lưu (số phiên bản dùng lại). Máy chủ bản cũ bỏ qua «have» → gửi đủ như trước.
    internal int GiongServed;

    private static string Bam(string data) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(data.AsSpan())), 0, 16);

    private JsonObject BanTrenMay()
    {
        var o = new JsonObject();
        foreach (var (db, sheet, _) in _store.AllVersions())
        {
            var (json, v) = _store.ReadVersioned(db, sheet);
            if (Exists(db, sheet)) o[db + "/" + sheet] = v + ":" + Bam(json);
        }
        return o;
    }

    private JsonNode DoiChieuItem(ModuleStore.SheetRow r, JsonObject have, bool px)
    {
        if (r.Data is null || have[r.DbKey + "/" + r.Sheet]?.ToString() is not { } h) return ChangeItem(r, 0, px);
        var i = h.IndexOf(':'); if (i < 0 || !long.TryParse(h[..i], out var v)) return ChangeItem(r, 0, px);
        if (h == r.Version + ":" + Bam(r.Data)) { Interlocked.Increment(ref GiongServed); return new JsonObject { ["db"] = r.DbKey, ["sheet"] = r.Sheet, ["v"] = r.Version, ["same"] = true }; }
        // bản của máy con là một bản trước còn giữ ở đây → chỉ gửi dòng đổi (máy con kiểm băm trước và sau khi ghép)
        return v > 0 && v < r.Version && _store.DataAtOrBefore(r.DbKey, r.Sheet, v) is { } old && Bam(old) == h[(i + 1)..] ? ChangeItem(r, v, px) : ChangeItem(r, 0, px);
    }

    private JsonNode ChangeItem(ModuleStore.SheetRow r, long since, bool px)
    {
        var o = new JsonObject { ["db"] = r.DbKey, ["sheet"] = r.Sheet, ["v"] = r.Version };
        if (px && since > 0 && r.Data is { Length: >= RowPatch.MinChars } data
            && _store.DataAtOrBefore(r.DbKey, r.Sheet, since) is { } old && RowPatch.Diff(old, data) is { } d)
        {
            o["patch"] = new JsonObject { ["bh"] = d.Bh, ["dh"] = d.Dh, ["ops"] = d.Ops };
            Interlocked.Increment(ref _patchesServed);
        }
        else o["data"] = r.Data;
        return o;
    }

    /// <summary>write: ghép gói dòng của máy con vào <paramref name="sheets"/> (đúng phiên bản + băm). Lệch → trả {ok:false, need:[…]} để máy con gửi cả bảng.</summary>
    private JsonObject? WritePatches(JsonObject req, string db, Dictionary<string, string?> sheets)
    {
        if (req["wp"] is not JsonObject wp || !ClientPx(req)) return null;
        var need = new JsonArray();
        foreach (var (s, node) in wp)
        {
            if (node is not JsonObject d) { need.Add(s); continue; }
            var bv = d["bv"]?.GetValue<long>() ?? -1;
            var (cur, cv) = _store.ReadVersioned(db, s);
            var res = cv == bv && Exists(db, s) ? RowPatch.ApplyChecked(cur, d["bh"]?.ToString() ?? "", d["ops"] as JsonArray, d["dh"]?.ToString() ?? "") : null;
            if (res is null) need.Add(s); else sheets[s] = res;
        }
        if (need.Count > 0) return new JsonObject { ["ok"] = false, ["need"] = need, ["error"] = "Cần gửi đủ cả bảng." };
        Interlocked.Add(ref _patchesServed, wp.Count);
        return null;
    }
}
