public enum MessageStatus
{
    Pending = 0,     // Создано, ещё нет ответа
    Answering = 1,   // Отправлено в AI
    Success = 2,     // Успешно получен ответ
    Failed = 3       // Ошибка при генерации
}