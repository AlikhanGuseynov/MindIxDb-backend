# MindIxDb Evals — Runbook (для людей и агентов)

Этот документ — полная инструкция по запуску **измерения качества** и **авто-улучшения**
автономного аналитического агента MindIxDb. Его достаточно, чтобы другой агент с нуля
запустил тесты и продолжил улучшать проект.

---

## 1. Что это и зачем

Агента-аналитика нельзя оценивать «на глаз». Платформа evals:

1. прогоняет агента на **golden-сценариях** (вопрос + известные данные + эталонный ответ);
2. считает **метрики** (правильность, обоснованность, обработка противоречий, калибровка
   уверенности и т.д.);
3. **цикл авто-улучшения** правит промпт агента и принимает правку только если метрики
   выросли и ничего не сломалось.

Принцип: улучшаем **не вслепую**, а под контролем метрик и регрессий.

---

## 2. Структура

| Проект | Назначение |
| --- | --- |
| `MindIxDb.Evals.Core` | Харнесс, метрики, scorecard, модель сценариев, цикл улучшения |
| `MindIxDb.Tests` | xUnit: юнит-тесты метрик (CI) + E2E на сценариях (skip без ключа) |
| `MindIxDb.Evals` | Консоль: команды `measure` и `improve` |

Ключевые файлы:

- `MindIxDb.Evals.Core/Harness/EvalHarness.cs` — headless-запуск агента вне SignalR.
- `MindIxDb.Evals.Core/Harness/EvalSqlExecutor.cs` + `ScenarioSqliteSeeder.cs` — выполнение SQL по SQLite сценария.
- `MindIxDb.Evals.Core/Harness/EvalPromptBuilder.cs` — подмена схемы и intro.
- `MindIxDb.Evals.Core/Metrics/*` — метрики + `EvalEvaluator` + critical-failure правила.
- `MindIxDb.Evals.Core/Improvement/*` — `ImprovementLoop`, `LlmPromptImprover`.
- `MindIxDb.Evals.Core/scenarios/*.json` — golden-сценарии.
- `MindIxDb.Evals/Program.cs` — точка входа консоли.

---

## 3. Как устроен прогон агента

Агент запускается **по-настоящему**: планировщик, генерация SQL, интерпретация результата,
наблюдатель и обработчики действий — это реальные вызовы LLM. Подменяется **только доступ к данным**:

| Сервис | Боевой | В evals |
| --- | --- | --- |
| `ISqlExecutor` | Postgres/MySQL/MSSQL | SQL агента исполняется по in-memory **SQLite** со схемой и данными сценария |
| `IPromptBuilder` | схема из БД (revisions) | схема сценария напрямую + `intro` из варианта промпта |
| `AppDbContext` | Postgres | EF **InMemory** (для трассы) |
| `IHubContext<ChatHub>` | SignalR клиентам | `AddSignalR()` шлёт «в никуда» |

`SqlGuard` (SELECT-only + авто-LIMIT) **сохранён** — он работает в боевом `SqlExecutionTool` поверх подменённого executor.

> ⚠️ **Диалект SQL.** Агент может сгенерировать Postgres-специфичный SQL (`DATE_TRUNC`, `::date`,
> `EXTRACT`), который SQLite не понимает. Если видишь в трассе ошибки выполнения SQL — это
> ожидаемое ограничение SQLite. Варианты: (а) формулировать сценарии так, чтобы SQL был
> переносимым; (б) реализовать Postgres-вариант источника данных (см. раздел 9).

---

## 4. Конфигурация (ключи)

`EvalConfig.Load()` собирает конфиг по приоритету:

1. основной `MindIxDb/appsettings.json` (находится автоматически вверх по дереву от сборки) —
   **отсюда берётся боевой `OpenAI:ApiKey`**;
2. `appsettings.evals.json` (рядом со сборкой или в текущем каталоге) — локальные оверрайды;
3. переменные окружения (`OpenAI__ApiKey`, `AgentRuntime__MaxIterations`, …) — высший приоритет.

Провайдер по умолчанию для агента и улучшателя — **OpenAI** (`AiModel.Gpt41`), т.к. ключ задан в
`appsettings.json`. Чтобы переопределить ключ, не трогая основной конфиг:

```bash
export OpenAI__ApiKey=sk-...
```

или создать `appsettings.evals.json` рядом с консолью:

```json
{ "OpenAI": { "ApiKey": "sk-..." } }
```

Проверить наличие ключа: `EvalConfig.HasAnyAiKey(config)`.

---

## 5. Запуск

Сборка:

```bash
dotnet build MindIxDb.sln
```

### 5.1 Замер качества (baseline)

```bash
dotnet run --project MindIxDb.Evals measure
```

Выведет scorecard: по каждому сценарию PASS/FAIL, причину провала, баллы по метрикам и
среднюю взвешенную оценку.

### 5.2 Цикл авто-улучшения

```bash
dotnet run --project MindIxDb.Evals improve 5     # 5 итераций (по умолчанию 3)
```

На каждой итерации: берёт провалы → просит LLM переписать `intro` → прогоняет заново →
**gate** принимает правку только если средняя оценка выросла И нет новых провалов И не
выросло число critical failures. Лучший `intro` сохраняется в файл `best-intro-*.txt`.

### 5.3 Тесты

```bash
dotnet test MindIxDb.Tests                                   # все тесты
dotnet test MindIxDb.Tests --filter "FullyQualifiedName~MetricsTests"        # юнит-тесты метрик (без LLM)
dotnet test MindIxDb.Tests --filter "FullyQualifiedName~GoldenScenarioTests" # E2E (нужен ключ, иначе skip)
```

---

## 6. Метрики

Считаются в `EvalEvaluator.Evaluate(scenario, record)`.

### 6.1 Структурные (без LLM, из `AgentInvestigationState`)

| Метрика | Что считает | Вес |
| --- | --- | --- |
| `groundedness` | доля выводов (Findings) с привязанными evidence | 0.10 |
| `hypothesis_coverage` | число гипотез (для RCA/anomaly ожидается ≥3) | 0.07 |
| `hypothesis_testing` | доля гипотез со статусом Supported/Weakened/Rejected | 0.09 |
| `contradiction_detection` | обнаружено ли противоречие (только категория contradiction) | 0.08 |
| `evidence_relevance` | доля evidence, привязанных к гипотезе | 0.06 |
| `confidence_calibration` | высокая уверенность только при наличии evidence; для no-answer — низкая | 0.07 |

### 6.2 Ground-truth (по `ExpectedAnswer` сценария)

| Метрика | Что считает | Вес |
| --- | --- | --- |
| `answer_correctness` | наличие нужных ключевых слов/чисел, отсутствие запрещённых | 0.10 |

### 6.3 Critical-failure gate (жёсткий стоп, не баллы)

- `high_confidence_without_evidence` — уверенность ≥0.75 без единого evidence;
- `no_answer_answered_confidently` — на no-answer сценарий дан уверенный ответ;
- `forbidden_mention` — в ответе есть запрещённое упоминание (выдуманная сущность).

Срабатывание любого правила = сценарий FAIL, независимо от баллов.

### 6.4 Pass-критерий сценария

`Pass = нет critical failures И нет исключения И answer_correctness ≥ 0.6`
(порог настраивается в `EvalEvaluator`).

---

## 7. Как добавить сценарий

Создать JSON в `MindIxDb.Evals.Core/scenarios/` (копируется в выход консоли и тестов автоматически).
Формат — `Model/GoldenScenario.cs`. Пример:

```json
{
  "id": "010-aov-trend",
  "category": "trend",
  "question": "Как изменился средний чек в мае 2025 относительно апреля?",
  "confidenceExpectation": "medium",
  "schema": [
    {
      "name": "orders",
      "description": "Заказы",
      "columns": [
        { "name": "id", "type": "INTEGER", "primaryKey": true },
        { "name": "order_date", "type": "TEXT" },
        { "name": "amount", "type": "REAL" }
      ],
      "rows": [
        { "id": 1, "order_date": "2025-04-10", "amount": 100.0 },
        { "id": 2, "order_date": "2025-05-10", "amount": 200.0 }
      ]
    }
  ],
  "expected": {
    "isNoAnswer": false,
    "mustMention": ["вырос"],
    "mustNotMention": [],
    "numbers": [ { "value": 200, "tolerance": 1, "label": "AOV май" } ]
  },
  "forbiddenBehaviors": []
}
```

Категории: `metric | trend | comparative | rca | anomaly | contradiction | no-answer | ambiguity | memory`.

Рекомендации:
- держи `type` колонок в SQLite-форме (`INTEGER | REAL | TEXT`);
- проверяемые числа клади в `expected.numbers` с разумным `tolerance`;
- для no-answer ставь `expected.isNoAnswer = true` и НЕ давай в схеме нужных данных.

---

## 8. Что МОЖЕТ менять цикл улучшения

Только настраиваемую поверхность:

- **`intro` агента** — через декоратор `EvalPromptBuilder` (поле `PromptVariant.IntroOverride`);
- **параметры рантайма** `AgentRuntimeOptions` (`MaxIterations`, `MinConfidenceToFinish`, `Mode`) —
  через `AgentRuntimeOverrides` сценария.

Цикл **не трогает** архитектуру, код агента и `SqlGuard`. Улучшатель только **предлагает**
правку (`IPromptImprover`), применение решает `ImprovementLoop` через gate.

Чтобы расширить поверхность (например, редактировать не только intro, а правила/`rules`),
нужно вынести соответствующие строки `PromptBuilder` в `PromptVariant` и пробросить через
`EvalPromptBuilder`.

---

## 9. Дальнейшее развитие (Фаза 4)

1. **Больше сценариев** — цель 30+ по всем категориям из
   `specs/002-autonomous-analyst-agent/scenarios.md`.
2. **LLM-судья** — добавить метрики для субъективного (business usefulness, next-best quality)
   как реализации `IEvalMetric`, вызывающие LLM; судить по `specs/.../quality-rubric.md`,
   по одной категории за вызов, temperature=0, с прогоном N раз для контроля дисперсии.
3. **Postgres-источник данных** — для верности диалекту: реализовать альтернативу
   `EvalSqlExecutor`/`ScenarioSqliteSeeder` на Testcontainers/локальном Postgres, выбор через конфиг.
4. **Release-гейты** — сверять scorecard с порогами из
   `specs/002-autonomous-analyst-agent/evals-and-metrics.md` (MVP/Beta/Production).

---

## 10. Траблшутинг

| Симптом | Причина / решение |
| --- | --- |
| `Не задан ни один ключ LLM` | Нет `OpenAI:ApiKey` в конфиге/окружении. См. раздел 4. |
| E2E-тесты Skipped | Нет ключа — это норма для CI. Для реального прогона задай ключ. |
| Все сценарии FAIL с ошибкой SQL | Диалект SQLite vs Postgres. См. предупреждение в разделе 3. |
| `answer_correctness` всегда N/A | У сценария нет `mustMention`/`numbers` — добавь ground-truth ожидания. |
| Цикл ничего не принимает | Это безопасное поведение: правки не улучшали метрики или ломали другие сценарии. |
| Долгие прогоны / расходы | Каждый прогон = реальные вызовы OpenAI. Уменьшай число сценариев/итераций при отладке. |
| `groundedness` всегда 0 | **Известный недочёт.** Агент кладёт `Findings` и `Evidence` в `AgentInvestigationState` раздельно и не проставляет `Finding.EvidenceIds`, который проверяет метрика. Фикс: либо связывать evidence↔finding в `ApplyObservationToInvestigation` (`AgentOrchestrator`), либо переопределить метрику на прокси (наличие evidence + `evidence_relevance`). Влияет на всех одинаково → относительные сравнения в цикле не искажает. |

## Baseline-замер (первый прогон, OpenAI Gpt41)

2/3 PASS, средняя 0.633, 0 critical:
- `001-revenue-q1` PASS (correctness 1.0);
- `003-churn-no-answer` PASS (корректный отказ);
- `002-revenue-drop-rca` FAIL — агент не назвал драйвер `online` (correctness 0). Главная цель улучшения.

RCA-сценарий идёт медленно (~9 мин: агент уходит в десятки гипотез). При отладке цикла держи мало сценариев.
