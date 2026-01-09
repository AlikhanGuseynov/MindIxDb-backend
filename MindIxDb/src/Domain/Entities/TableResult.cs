using System;

namespace MindixDb.Domain.Entities;

public class TableResult
{
    public Guid Id { get; set; }

    // Привязка к сообщению-ответу бота (контейнер, где лежит Table MessagePart)
    public Guid MessageId { get; set; }

    // Чтобы быстро проверять доступ (пользователь имеет доступ к чату)
    public long ChatId { get; set; }

    // Контекст проекта/БД (важно для многопроектности)
    public long ProjectId { get; set; }
    public long DatabaseId { get; set; }

    // Связь с шагом оркестрации (для дебага/трекинга)
    public string StepId { get; set; } = default!;

    // Храним JSON строками (на первом этапе быстро и просто)
    // columnsJson: [{ "name": "...", "type": "..." }, ...]
    public string ColumnsJson { get; set; } = default!;

    // rowsJson: [ ["January",1200,45], ["February",1100,42], ... ]
    public string RowsJson { get; set; } = default!;

    // Метаданные результата
    public int RowCount { get; set; }
    public bool Truncated { get; set; }

    // Время для уборки старых результатов (опционально, но полезно)
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ExpiresAt { get; set; }
}