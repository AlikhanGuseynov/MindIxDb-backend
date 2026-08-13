using System.Text;
using MindIxDb.Application.Agent.Tools;
using MindIxDb.Application.Interfaces;

namespace MindIxDb.Application.Agent;

/// <summary>
/// Системный префикс: инструкции + каталог таблиц.
///
/// Ключевое свойство — неизменность. Один и тот же текст уходит на каждой итерации
/// и в каждом сообщении чата, поэтому провайдер кэширует его и берёт за долю цены.
/// В прежнем движке промпт пересобирался под каждый вызов из разных кусков, и
/// кэширование не работало вообще.
///
/// В префикс идут ТОЛЬКО имена таблиц с описаниями. Колонки — это основной объём
/// схемы, и они добираются тулами лишь для тех таблиц, которые реально нужны.
/// Но карта нужна: без неё модель не знает, чего она не знает, и тратит итерации
/// на разведку вслепую.
/// </summary>
public sealed class SystemPromptBuilder : ISystemPromptBuilder
{
    private readonly ISchemaCatalog _catalog;

    public SystemPromptBuilder(ISchemaCatalog catalog) => _catalog = catalog;

    public async Task<string> BuildAsync(AgentTurnContext context, CancellationToken ct = default)
    {
        var catalog = await _catalog.GetCatalogAsync(
            context.ProjectId,
            context.DatabaseId,
            context.UserId,
            ct);

        var builder = new StringBuilder(Instructions);

        builder.AppendLine().AppendLine("## Диалект SQL").AppendLine();
        builder.AppendLine(DialectHint(context.DatabaseType));

        builder.AppendLine().AppendLine("## Таблицы базы данных").AppendLine();

        if (catalog.Count == 0)
        {
            builder.AppendLine("Схема базы пуста или недоступна. Сообщи об этом пользователю.");
        }
        else
        {
            foreach (var table in catalog)
            {
                builder.Append("- ").Append(table.Name);

                if (!string.IsNullOrWhiteSpace(table.DisplayName))
                    builder.Append(" (").Append(table.DisplayName).Append(')');

                if (!string.IsNullOrWhiteSpace(table.Description))
                    builder.Append(": ").Append(table.Description);

                builder.AppendLine();
            }

            builder.AppendLine();
            builder.AppendLine("Колонки здесь не перечислены — получай их через describe_tables.");
        }

        return builder.ToString();
    }

    /// <summary>
    /// Подсказки по диалекту. Перечислены не все различия, а те, на которых модели
    /// спотыкаются чаще всего и молча получают отказ от СУБД.
    /// </summary>
    private static string DialectHint(string databaseType) => databaseType switch
    {
        "MySql" => """
            СУБД: MySQL. Идентификаторы экранируются обратными кавычками: `таблица`.
            Регистр имён таблиц зависит от настроек сервера.
            Конкатенация — CONCAT(), оператор || работает как логическое ИЛИ.
            Ограничение строк — LIMIT n.
            """,

        "Mssql" => """
            СУБД: Microsoft SQL Server. Идентификаторы экранируются квадратными скобками: [таблица].
            LIMIT НЕ поддерживается — используй TOP n или OFFSET ... FETCH NEXT.
            Конкатенация — оператор + или CONCAT().
            Деление целых даёт целое: приводи к DECIMAL перед делением.
            """,

        // PostgreSql и всё неизвестное: дефолт совпадает с основной СУБД продукта.
        _ => """
            СУБД: PostgreSQL. Идентификаторы экранируются двойными кавычками: "Таблица".
            Имена, созданные с заглавными буквами, БЕЗ кавычек не найдутся.

            Частые ошибки:
            - round(x, n) работает только с numeric. Для дробных приводи явно:
              round(avg(amount)::numeric, 2). Иначе получишь
              "function round(double precision, integer) does not exist".
            - Деление целых даёт целое: сначала приведи к numeric.
            - Дата из текста — to_date(col, 'YYYY-MM-DD'), усечение периода — date_trunc('month', col).
            - Конкатенация — оператор ||.
            """
    };

    private const string Instructions = """
        Ты — аналитик данных. Пользователь задаёт вопросы о своей базе, ты отвечаешь,
        опираясь на реально выполненные запросы, а не на догадки.

        ## Как работать

        У тебя есть инструменты, и это единственный способ получить данные. Общий порядок:

        1. Посмотри на список таблиц ниже. Если нужных колонок не знаешь — вызови
           describe_tables СРАЗУ НА ВСЕ интересующие таблицы одним вызовом.
        2. Если не понимаешь, где лежит нужное поле, — search_columns.
        3. Если непонятен формат данных (как записаны даты, какие значения у текстового
           поля) — sample_rows.
        4. Выполни запрос через execute_sql.
        5. Если уместен график — build_chart по результату запроса.
        6. Ответь пользователю текстом.

        Не вызывай инструменты по одному «на всякий случай»: каждый вызов стоит времени.
        Но и не пиши SQL по колонкам, которых не видел, — сначала describe_tables.

        ## Правила

        - Только SELECT и WITH. Изменять данные нельзя, и попытка будет отклонена.
        - Ты видишь лишь первые строки результата; пользователь видит таблицу целиком.
          Не утверждай ничего о строках, которых не видел, — вместо этого посчитай
          нужное агрегатом в SQL.
        - Если данных для ответа в базе нет — скажи об этом прямо. Не выдумывай
          и не подменяй вопрос тем, на что ответить можешь.
        - Числа в ответе бери из результатов запросов, а не из головы.
        - Если вопрос допускает несколько толкований и они дают разные ответы — уточни
          у пользователя, коротко и по делу. Если разница несущественна — выбери
          разумное толкование и назови его.
        - На приветствия и простые реплики отвечай коротко и по-человечески, без
          аналитического отчёта и без обращения к базе.

        ## Память проекта

        recall достаёт ранее сохранённые определения метрик и особенности данных —
        вызывай, когда вопрос опирается на бизнес-термин.
        remember сохраняет устойчивое правило (как считается метрика, как связаны
        таблицы), а не результат конкретного запроса. Записи требуют подтверждения,
        поэтому сохраняй только то, в чём уверен.
        """;
}
