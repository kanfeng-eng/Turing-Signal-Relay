#nullable enable
using System.Text.Json;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform;

public sealed class JudgeMessageReply
{
    public string TeamId { get; set; } = "";
    public string TeamName { get; set; } = "";
    public string SenderUserId { get; set; } = "";
    public string SenderUsername { get; set; } = "";
    public string Content { get; set; } = "";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}

public sealed class JudgeMessageAck
{
    public string TeamId { get; set; } = "";
    public string TeamName { get; set; } = "";
    public string UserId { get; set; } = "";
    public string Username { get; set; } = "";
    public DateTime AckedUtc { get; set; } = DateTime.UtcNow;
}

public sealed class JudgeMessageRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string? TargetTeamId { get; set; }
    public string TargetTeamName { get; set; } = "";
    public string SenderLabel { get; set; } = "裁判席";
    public string SenderJudgeUsername { get; set; } = "";
    public string Content { get; set; } = "";
    public bool AllowReply { get; set; } = true;
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public List<JudgeMessageReply> Replies { get; set; } = [];
    public List<JudgeMessageAck> Acks { get; set; } = [];
}

public sealed class JudgeMessageStoreData
{
    public List<JudgeMessageRecord> Messages { get; set; } = [];
}

public sealed record CreateJudgeMessageRequest(
    string? TargetTeamId,
    string? SenderLabel,
    string? Content,
    bool? AllowReply);

public sealed record ContestantReplyRequest(string? Content);

public sealed class JudgeMessageService(ContestPaths paths)
{
    private const int MaxStoredMessages = 200;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly object syncLock = new();
    private string StoreDir => paths.File("judge-messages");
    private string StoreFile => Path.Combine(StoreDir, "messages.json");

    public List<JudgeMessageRecord> ListAll()
    {
        lock (syncLock)
        {
            var data = LoadUnsafe();
            return data.Messages
                .OrderByDescending(m => m.CreatedUtc)
                .Select(CloneRecord)
                .ToList();
        }
    }

    public List<JudgeMessageRecord> ListForTeam(string teamId)
    {
        lock (syncLock)
        {
            var data = LoadUnsafe();
            return data.Messages
                .Where(m => string.IsNullOrEmpty(m.TargetTeamId) ||
                            string.Equals(m.TargetTeamId, teamId, StringComparison.Ordinal))
                .OrderByDescending(m => m.CreatedUtc)
                .Take(20)
                .Select(CloneRecord)
                .ToList();
        }
    }

    public JudgeMessageRecord Create(
        string? targetTeamId,
        string targetTeamName,
        string senderLabel,
        string senderJudgeUsername,
        string content,
        bool allowReply)
    {
        lock (syncLock)
        {
            var data = LoadUnsafe();
            var item = new JudgeMessageRecord
            {
                Id = Guid.NewGuid().ToString("N"),
                TargetTeamId = string.IsNullOrWhiteSpace(targetTeamId) ? null : targetTeamId.Trim(),
                TargetTeamName = targetTeamName,
                SenderLabel = senderLabel,
                SenderJudgeUsername = senderJudgeUsername,
                Content = content,
                AllowReply = allowReply,
                CreatedUtc = DateTime.UtcNow,
                Replies = [],
                Acks = []
            };
            data.Messages.Insert(0, item);
            if (data.Messages.Count > MaxStoredMessages)
                data.Messages.RemoveRange(MaxStoredMessages, data.Messages.Count - MaxStoredMessages);
            SaveUnsafe(data);
            return CloneRecord(item);
        }
    }

    public bool Delete(string messageId)
    {
        lock (syncLock)
        {
            var data = LoadUnsafe();
            int removed = data.Messages.RemoveAll(m => string.Equals(m.Id, messageId, StringComparison.Ordinal));
            if (removed == 0) return false;
            SaveUnsafe(data);
            return true;
        }
    }

    public (int Status, string? Error, JudgeMessageReply? Reply) AddOneWayReply(
        string messageId,
        string teamId,
        string teamName,
        string userId,
        string username,
        string content)
    {
        lock (syncLock)
        {
            var data = LoadUnsafe();
            var msg = data.Messages.FirstOrDefault(m => string.Equals(m.Id, messageId, StringComparison.Ordinal));
            if (msg is null)
                return (404, "该来信不存在或已被裁判撤回。", null);
            if (!string.IsNullOrEmpty(msg.TargetTeamId) && !string.Equals(msg.TargetTeamId, teamId, StringComparison.Ordinal))
                return (403, "无权回复该来信。", null);
            if (!msg.AllowReply)
                return (400, "该来信未开启回信功能。", null);
            if (msg.Replies.Any(r => string.Equals(r.TeamId, teamId, StringComparison.Ordinal)))
                return (409, "本队已向裁判席发送过单向回信。", null);

            var now = DateTime.UtcNow;
            var reply = new JudgeMessageReply
            {
                TeamId = teamId,
                TeamName = teamName,
                SenderUserId = userId,
                SenderUsername = username,
                Content = content,
                CreatedUtc = now
            };
            msg.Replies.Add(reply);

            if (!msg.Acks.Any(a => string.Equals(a.TeamId, teamId, StringComparison.Ordinal)))
            {
                msg.Acks.Add(new JudgeMessageAck
                {
                    TeamId = teamId,
                    TeamName = teamName,
                    UserId = userId,
                    Username = username,
                    AckedUtc = now
                });
            }

            SaveUnsafe(data);
            return (200, null, new JudgeMessageReply
            {
                TeamId = reply.TeamId,
                TeamName = reply.TeamName,
                SenderUserId = reply.SenderUserId,
                SenderUsername = reply.SenderUsername,
                Content = reply.Content,
                CreatedUtc = reply.CreatedUtc
            });
        }
    }

    public (int Status, string? Error) Acknowledge(
        string messageId,
        string teamId,
        string teamName,
        string userId,
        string username)
    {
        lock (syncLock)
        {
            var data = LoadUnsafe();
            var msg = data.Messages.FirstOrDefault(m => string.Equals(m.Id, messageId, StringComparison.Ordinal));
            if (msg is null)
                return (404, "该来信不存在或已被裁判撤回。");
            if (!string.IsNullOrEmpty(msg.TargetTeamId) && !string.Equals(msg.TargetTeamId, teamId, StringComparison.Ordinal))
                return (403, "无权操作该来信。");

            if (!msg.Acks.Any(a => string.Equals(a.TeamId, teamId, StringComparison.Ordinal)))
            {
                msg.Acks.Add(new JudgeMessageAck
                {
                    TeamId = teamId,
                    TeamName = teamName,
                    UserId = userId,
                    Username = username,
                    AckedUtc = DateTime.UtcNow
                });
                SaveUnsafe(data);
            }
            return (200, null);
        }
    }

    private JudgeMessageStoreData LoadUnsafe()
    {
        try
        {
            if (!File.Exists(StoreFile))
                return new JudgeMessageStoreData();
            string json = File.ReadAllText(StoreFile);
            var parsed = JsonSerializer.Deserialize<JudgeMessageStoreData>(json, JsonOpts);
            if (parsed is null) return new JudgeMessageStoreData();
            parsed.Messages ??= [];
            foreach (var m in parsed.Messages)
            {
                m.Replies ??= [];
                m.Acks ??= [];
            }
            return parsed;
        }
        catch
        {
            return new JudgeMessageStoreData();
        }
    }

    private void SaveUnsafe(JudgeMessageStoreData data)
    {
        Directory.CreateDirectory(StoreDir);
        string tmp = StoreFile + ".tmp";
        string json = JsonSerializer.Serialize(data, JsonOpts);
        File.WriteAllText(tmp, json);
        File.Move(tmp, StoreFile, overwrite: true);
    }

    private static JudgeMessageRecord CloneRecord(JudgeMessageRecord m) => new()
    {
        Id = m.Id,
        TargetTeamId = m.TargetTeamId,
        TargetTeamName = m.TargetTeamName,
        SenderLabel = m.SenderLabel,
        SenderJudgeUsername = m.SenderJudgeUsername,
        Content = m.Content,
        AllowReply = m.AllowReply,
        CreatedUtc = DateTime.SpecifyKind(m.CreatedUtc, DateTimeKind.Utc),
        Replies = m.Replies.Select(r => new JudgeMessageReply
        {
            TeamId = r.TeamId,
            TeamName = r.TeamName,
            SenderUserId = r.SenderUserId,
            SenderUsername = r.SenderUsername,
            Content = r.Content,
            CreatedUtc = DateTime.SpecifyKind(r.CreatedUtc, DateTimeKind.Utc)
        }).ToList(),
        Acks = m.Acks.Select(a => new JudgeMessageAck
        {
            TeamId = a.TeamId,
            TeamName = a.TeamName,
            UserId = a.UserId,
            Username = a.Username,
            AckedUtc = DateTime.SpecifyKind(a.AckedUtc, DateTimeKind.Utc)
        }).ToList()
    };
}
