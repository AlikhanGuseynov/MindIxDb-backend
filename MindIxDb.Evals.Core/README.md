# MindIxDb Evals — платформа авто-улучшения аналитического агента

Измеряет качество автономного агента на golden-сценариях и автоматически улучшает его
промпт по метрикам (не вслепую). Платформа **построена и собирается**; реальные прогоны
(стоят денег — вызовы LLM) запускаются вручную.

## Состав

| Проект | Роль |
| --- | --- |
| `MindIxDb.Evals.Core` | Харнесс (headless-запуск агента), метрики, scorecard, сценарии, цикл улучшения |
| `MindIxDb.Tests` | xUnit: юнит-тесты метрик (CI) + E2E на сценариях (skip без ключей) |
| `MindIxDb.Evals` | Консоль: `measure` (замер) и `improve` (цикл улучшения) |

## Как это работает

- Агент запускается **по-настоящему** (planner / SQL-gen / interpreter / observer — реальные LLM),
  подменяется только доступ к данным:
  - `ISqlExecutor` → выполнение SQL по in-memory **SQLite** со схемой и данными сценария;
  - `IPromptBuilder` → схема сценария напрямую + intro из варианта промпта.
- Метрики считаются из `AgentInvestigationState` (структурные, без LLM) и из `ExpectedAnswer`
  (ground-truth). Critical-failure правила — жёсткий стоп независимо от баллов.
- Цикл улучшения: baseline → правка intro (LLM) → прогон → **gate** (принять только если средняя
  оценка выросла И нет новых провалов И не выросли critical failures) → иначе откат.

## Запуск

Нужен ключ хотя бы одного LLM. Через переменные окружения:

```bash
export OpenAI__ApiKey=sk-...        # или DeepSeek__ApiKey / Gemini__ApiKey
```

или `appsettings.evals.json` рядом со сборкой:

```json
{ "OpenAI": { "ApiKey": "sk-..." } }
```

Замер качества (baseline scorecard):

```bash
dotnet run --project MindIxDb.Evals measure
```

Цикл авто-улучшения (по умолчанию 3 итерации):

```bash
dotnet run --project MindIxDb.Evals improve 5
```

E2E-регрессии как тесты (пропускаются без ключа):

```bash
dotnet test MindIxDb.Tests --filter "FullyQualifiedName~GoldenScenarioTests"
```

## Добавить сценарий

Положить JSON в `MindIxDb.Evals.Core/scenarios/` (формат — см. существующие файлы и
`Model/GoldenScenario.cs`). Файлы копируются в выходные каталоги консоли и тестов автоматически.

## Что цикл МОЖЕТ менять

Только настраиваемую поверхность: `intro` агента (через декоратор `PromptBuilder`) и параметры
рантайма (`AgentRuntimeOptions`). Архитектуру, SQL-guard и код агента цикл не трогает.
