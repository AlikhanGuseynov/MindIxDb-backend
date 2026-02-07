# Frontend Integration Points

> Руководство для фронтенд-разработчиков по интеграции с 6-фазной архитектурой чата.
> Описывает новые события, UI-элементы и изменения относительно предыдущей архитектуры.

---

## 1. Обзор 6-фазной архитектуры

```
Phase 1: Intent Analysis    → updateStatus("analyzing")
Phase 2: Pre-flight Checks  → updateStatus("preflight")
Phase 3: Planning            → updateStatus("planning")
Phase 4: Execution           → updateStatus("executing") → updateStatus("running:*")
Phase 5: Response Formation  → (без события, внутренняя логика)
Phase 6: Context Update      → messagePartAdded("suggestions") (опционально)
```

Каждая фаза может завершить цикл досрочно (early exit) или продолжить к следующей.

---

## 2. Новые UI-элементы

### 2.1 Phase Status Indicator

Индикатор текущей фазы обработки. Показывается пока `status === "Answering"`.

```typescript
// Подписка на updateStatus
connection.on("updateStatus", (dto: UpdateStatusDto) => {
  if (dto.messageId === currentBotMessageId) {
    setPhaseStatus(dto.status);
    setPhaseDetail(dto.detail);
  }
});
```

**Рекомендуемый UI:**

| Status | Иконка/Анимация | Текст |
|--------|-----------------|-------|
| `"analyzing"` | Лупа | Анализирую вопрос... |
| `"preflight"` | Чек-лист | Проверяю возможность... |
| `"planning"` | Шестерёнки | Строю план... |
| `"executing"` | Ракета | Выполняю... |
| `"running:ExecuteSql"` | БД-иконка | Выполняю SQL-запрос... |
| `"running:BuildChart"` | График | Строю график... |
| `"running:Explain"` | Текст | Анализирую результаты... |
| `"running:Summarize"` | Документ | Подвожу итоги... |
| `"running:Answer"` | Чат | Формирую ответ... |

### 2.2 Step Progress Tracker

Трекер шагов выполнения. Показывает прогресс Phase 4.

```typescript
interface StepState {
  stepId: string;
  type: string;
  status: "Running" | "Success" | "Failed" | "Skipped";
}

const [steps, setSteps] = useState<Map<string, StepState>>(new Map());

connection.on("stepStarted", (step: MessageStepDto) => {
  setSteps(prev => new Map(prev).set(step.stepId, {
    stepId: step.stepId,
    type: step.type,
    status: "Running",
  }));
});

connection.on("stepCompleted", (data: { stepId: string; type: string; status: string }) => {
  setSteps(prev => {
    const next = new Map(prev);
    const existing = next.get(data.stepId);
    if (existing) {
      next.set(data.stepId, { ...existing, status: data.status as any });
    }
    return next;
  });
});
```

### 2.3 Clarification UI (Phase 1 Early Exit)

Когда AI не уверен в намерении пользователя, отображается запрос уточнения.

**Определение:** `MessagePart` с `type="Text"` и `payloadJson` содержащий `stepId: "clarification"`.

```typescript
function isClarification(part: MessagePartResDto): boolean {
  if (part.type !== "Text") return false;
  const payload = JSON.parse(part.payloadJson) as TextPayload;
  return payload.stepId === "clarification";
}
```

**Рекомендуемый UI:** Карточка с маркированным списком вопросов уточнения. Можно добавить быстрые кнопки для ответов.

### 2.4 Pre-flight Warnings / Blockers (Phase 2)

**Блокеры** (`stepId: "preflight"`):
- Сообщение с `status=Failed`
- Красная карточка с причинами блокировки

**Предупреждения** (`stepId: "preflight-warnings"`):
- Жёлтая карточка с предупреждениями
- Выполнение продолжается после предупреждений

```typescript
function isPreflightWarning(part: MessagePartResDto): boolean {
  if (part.type !== "Text") return false;
  const payload = JSON.parse(part.payloadJson) as TextPayload;
  return payload.stepId === "preflight-warnings";
}
```

### 2.5 Suggestions Panel (Phase 6)

Follow-up вопросы, предложенные AI. Появляются в конце ответа.

**Определение:** `MessagePart` с `type="Text"` и `stepId: "suggestions"`.

```typescript
function isSuggestion(part: MessagePartResDto): boolean {
  if (part.type !== "Text") return false;
  const payload = JSON.parse(part.payloadJson) as TextPayload;
  return payload.stepId === "suggestions";
}
```

**Рекомендуемый UI:** Набор кликабельных чипов/кнопок. По клику — отправить текст предложения как новое сообщение.

```typescript
function handleSuggestionClick(text: string) {
  // Извлечь текст предложения из маркированного списка
  const question = text.replace(/^• /, "");
  connection.invoke("SendMessage", hashChatId, question);
}
```

### 2.6 Checkpoint Notes

Заметки от пост-проверки результатов. Появляются после Table-part.

**Определение:** `stepId` заканчивается на `"-notes"`.

```typescript
function isCheckpointNote(part: MessagePartResDto): boolean {
  if (part.type !== "Text") return false;
  const payload = JSON.parse(part.payloadJson) as TextPayload;
  return payload.stepId.endsWith("-notes");
}
```

**Типичные заметки:**
- `"Запрос вернул 0 строк..."` — пустой результат
- `"Результат был усечён из-за LIMIT..."` — обрезанные данные
- `"Результат содержит NULL-значения..."` — NULL в данных

**Рекомендуемый UI:** Информационный баннер (info-уровень) под таблицей.

---

## 3. Рендеринг MessagePart по типам

### 3.1 Router компонент

```typescript
function MessagePartRenderer({ part }: { part: MessagePartResDto }) {
  const payload = JSON.parse(part.payloadJson);

  switch (part.type) {
    case "Text":
      if (payload.stepId === "clarification") return <ClarificationCard payload={payload} />;
      if (payload.stepId === "preflight") return <BlockerCard payload={payload} />;
      if (payload.stepId === "preflight-warnings") return <WarningCard payload={payload} />;
      if (payload.stepId === "suggestions") return <SuggestionsPanel payload={payload} />;
      if (payload.stepId.endsWith("-notes")) return <CheckpointNote payload={payload} />;
      return <TextBlock payload={payload} />;

    case "Table":
      return <DataTable payload={payload} />;

    case "Chart":
      return <EChartsRenderer payload={payload} />;

    case "Error":
      return <ErrorCard payload={payload} />;

    default:
      return null;
  }
}
```

### 3.2 Text Rendering

```typescript
function TextBlock({ payload }: { payload: TextPayload }) {
  return <Markdown>{payload.text}</Markdown>;
}
```

> Текст может содержать Markdown-форматирование.

### 3.3 Table Rendering

```typescript
function DataTable({ payload }: { payload: TablePayload }) {
  const { columns, tableRef, title } = payload;

  return (
    <div>
      <h4>{title}</h4>
      <table>
        <thead>
          <tr>
            {columns.map(col => <th key={col.name}>{col.name}</th>)}
          </tr>
        </thead>
        <tbody>
          {tableRef.preview.map((row, i) => (
            <tr key={i}>
              {row.map((cell, j) => (
                <td key={j}>{cell === null ? "NULL" : String(cell)}</td>
              ))}
            </tr>
          ))}
        </tbody>
      </table>
      {tableRef.truncated && (
        <div>Показано {tableRef.preview.length} из {tableRef.rowCount}+ строк (данные обрезаны LIMIT)</div>
      )}
      {tableRef.rowCount > tableRef.previewLimit && tableRef.resultId && (
        <button onClick={() => loadFullData(tableRef.resultId!)}>
          Загрузить все {tableRef.rowCount} строк
        </button>
      )}
    </div>
  );
}
```

### 3.4 Chart Rendering

```typescript
function EChartsRenderer({ payload }: { payload: ChartPayload }) {
  const chartRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (!chartRef.current) return;
    const chart = echarts.init(chartRef.current);
    chart.setOption(payload.spec);
    return () => chart.dispose();
  }, [payload.spec]);

  return (
    <div>
      <h4>{payload.title}</h4>
      <div ref={chartRef} style={{ width: "100%", height: 400 }} />
    </div>
  );
}
```

> `payload.spec` — уже объект ECharts, передавать напрямую в `setOption()`.

### 3.5 Error Rendering

```typescript
function ErrorCard({ payload }: { payload: ErrorPayload }) {
  return (
    <div className="error-card">
      <span>Ошибка в шаге {payload.stepId}:</span>
      <p>{payload.message}</p>
    </div>
  );
}
```

---

## 4. Управление состоянием сообщения

### 4.1 Жизненный цикл бот-сообщения

```
newMessage (status=Answering)
  ↓
updateStatus (analyzing → preflight → planning → executing → running:*)
  ↓
stepStarted / messagePartAdded / stepCompleted  (повторяется для каждого шага)
  ↓
updateMessage (финальное состояние: status=Success/Failed, parts=[...])
```

### 4.2 State machine

```typescript
type BotMessageState =
  | "idle"           // до получения первого newMessage
  | "answering"      // newMessage с status=Answering
  | "analyzing"      // updateStatus("analyzing")
  | "preflight"      // updateStatus("preflight")
  | "planning"       // updateStatus("planning")
  | "executing"      // updateStatus("executing") или updateStatus("running:*")
  | "done"           // updateMessage получен
  | "failed";        // updateMessage с status=Failed

interface BotMessageUIState {
  state: BotMessageState;
  phaseDetail: string | null;
  currentStepType: string | null;  // тип текущего шага (из "running:{type}")
  parts: MessagePartResDto[];       // накопленные parts
  steps: Map<string, StepState>;    // трекер шагов
}
```

### 4.3 Обработка событий

```typescript
// 1. Новое бот-сообщение
connection.on("newMessage", (msg: NewMessageEvent) => {
  if (msg.senderId === BOT_USER_ID && msg.status === "Answering") {
    setBotState({ state: "answering", parts: [], steps: new Map(), ... });
  }
});

// 2. Смена фазы
connection.on("updateStatus", (dto: UpdateStatusDto) => {
  const status = dto.status;
  if (status.startsWith("running:")) {
    setBotState(prev => ({
      ...prev,
      state: "executing",
      currentStepType: status.replace("running:", ""),
      phaseDetail: dto.detail,
    }));
  } else {
    setBotState(prev => ({
      ...prev,
      state: status as BotMessageState,
      phaseDetail: dto.detail,
      currentStepType: null,
    }));
  }
});

// 3. Новая часть ответа (стриминг)
connection.on("messagePartAdded", (part: MessagePartResDto) => {
  setBotState(prev => ({
    ...prev,
    parts: [...prev.parts, part].sort((a, b) => a.order - b.order),
  }));
});

// 4. Финализация
connection.on("updateMessage", (msg: MessageResDto) => {
  setBotState(prev => ({
    ...prev,
    state: msg.status === MessageStatus.Failed ? "failed" : "done",
    parts: msg.parts,  // заменяем на полный набор с сервера
  }));
});
```

### 4.4 Инкрементальный рендеринг

Parts приходят **по одному** через `messagePartAdded`. Отображать каждый part сразу при получении (streaming UX):

```typescript
// При каждом messagePartAdded — добавить part в конец списка
// При updateMessage — заменить весь список parts на серверную версию (source of truth)
```

---

## 5. Обработка ошибок и edge cases

### 5.1 Уровни ошибок

| Уровень | Событие | Что показать |
|---------|---------|-------------|
| **Phase-level failure** | `updateMessage` с `status=3` | Красный баннер с `errorMessage` |
| **Step failure** | `messagePartAdded` type=`"Error"` | Красная карточка для конкретного шага |
| **Skipped step** | `messagePartAdded` type=`"Text"` с текстом "...пропущен..." | Серая карточка "шаг пропущен" |
| **Partial success** | `updateMessage` с `status=2`, но есть Error-parts | Зелёный статус + ошибки в деталях |
| **Pre-flight blocker** | `messagePartAdded` с `stepId="preflight"` | Блокирующая ошибка, `status=3` |
| **Clarification** | `messagePartAdded` с `stepId="clarification"` | Уточняющий вопрос, `status=2` |

### 5.2 Partial Success

Новая архитектура поддерживает **частичный успех**: если один шаг провалился, другие продолжают выполняться. Финальный `status` будет `Success` (2), если хотя бы один шаг выполнен успешно.

```typescript
function hasErrors(parts: MessagePartResDto[]): boolean {
  return parts.some(p => p.type === "Error");
}

function isPartialSuccess(msg: MessageResDto): boolean {
  return msg.status === MessageStatus.Success && hasErrors(msg.parts);
}
```

### 5.3 Dependency-based Skipping

Если шаг зависит от провалившегося шага, он будет пропущен. В UI это отображается как Text-part:

```json
{
  "stepId": "step3",
  "text": "Шаг step3 (Summarize) пропущен: зависимый шаг не выполнен."
}
```

### 5.4 Таймауты и отключения

- SQL-запрос таймаутится через **30 секунд** → step Failed + Error part
- SignalR может отключиться → при переподключении вызвать `GET /api/chat/{chatId}/messages` для восстановления состояния
- Если `updateMessage` не пришёл через разумное время после `newMessage(Answering)` — показать индикатор ожидания

---

## 6. Изменения относительно предыдущей архитектуры

### 6.1 Новые события updateStatus

**Было:** никаких событий между `newMessage(Answering)` и первым `stepStarted`.

**Стало:** 4 новых статуса фаз — `"analyzing"`, `"preflight"`, `"planning"`, `"executing"` + детализация `"running:{type}"`.

### 6.2 Новые специальные stepId в Text-parts

| stepId | Когда появляется | Фаза |
|--------|-----------------|-------|
| `"clarification"` | AI запрашивает уточнение | Phase 1 |
| `"preflight"` | Блокирующие проблемы обнаружены | Phase 2 |
| `"preflight-warnings"` | Предупреждения (не блокируют) | Phase 2 |
| `"{stepId}-notes"` | Заметки пост-валидации | Phase 4 |
| `"suggestions"` | Предложения follow-up вопросов | Phase 6 |

### 6.3 Partial success вместо полного провала

**Было:** если один шаг падал — весь ответ помечался как `Failed`.

**Стало:** провал одного шага не останавливает выполнение. Зависимые шаги пропускаются, независимые продолжаются. `Status=Failed` только если **все** шаги провалились.

### 6.4 Error parts

**Было:** ошибки шагов не отображались отдельно.

**Стало:** каждый провалившийся шаг генерирует `MessagePart` типа `"Error"` с `{ stepId, message }`.

### 6.5 Checkpoint notes

**Было:** никаких дополнительных заметок о результатах.

**Стало:** после успешного SQL-шага могут появиться заметки:
- Пустой результат (0 строк)
- Обрезанные данные (LIMIT)
- NULL-значения в результатах

---

## 7. Рекомендуемые действия по интеграции

### Минимальная интеграция (быстрый старт)

1. Подписаться на `updateStatus` — показывать текст `detail` пользователю
2. Подписаться на `messagePartAdded` — рендерить parts инкрементально
3. Обработать `updateMessage` — заменить промежуточное состояние на финальное
4. Парсить `payloadJson` по `type` для рендеринга

### Полная интеграция

1. **Phase Indicator** — визуальный прогресс по фазам (analyzing → preflight → planning → executing)
2. **Step Tracker** — прогресс-бар шагов с иконками типов
3. **Clarification UI** — карточка с вопросами и кнопками быстрого ответа
4. **Pre-flight Warnings** — жёлтый баннер с предупреждениями
5. **Suggestions Panel** — чипы follow-up вопросов (кликабельные)
6. **Error Recovery** — показ ошибок конкретных шагов, а не общий "Ошибка"
7. **Checkpoint Notes** — инфо-баннеры под таблицами
8. **Partial Success** — индикация "выполнено частично" с деталями

---

## 8. Примеры подключения SignalR

### 8.1 Инициализация

```typescript
import * as signalR from "@microsoft/signalr";

const connection = new signalR.HubConnectionBuilder()
  .withUrl("/hubs/chat", {
    accessTokenFactory: () => getJwtToken(),
  })
  .withAutomaticReconnect()
  .build();

await connection.start();
await connection.invoke("JoinChatGroup", hashChatId);
```

### 8.2 Полная подписка на события

```typescript
// Новое сообщение (user или bot)
connection.on("newMessage", (msg: NewMessageEvent) => {
  addMessage(msg);
});

// Смена фазы
connection.on("updateStatus", (dto: UpdateStatusDto) => {
  updateMessagePhase(dto.messageId, dto.status, dto.detail);
});

// Начало шага
connection.on("stepStarted", (step: MessageStepDto) => {
  addStep(step);
});

// Новая часть ответа
connection.on("messagePartAdded", (part: MessagePartResDto) => {
  addPart(part.messageId, part);
});

// Завершение шага
connection.on("stepCompleted", (data: { messageId: string; stepId: string; type: string; status: string }) => {
  updateStepStatus(data.stepId, data.status);
});

// Финальное обновление сообщения
connection.on("updateMessage", (msg: MessageResDto) => {
  finalizeMessage(msg);
});
```

### 8.3 Отправка сообщения

```typescript
async function sendMessage(hashChatId: string, text: string) {
  // Оптимистичный UI: показать сообщение пользователя сразу
  addOptimisticUserMessage(text);

  // Отправить через SignalR
  await connection.invoke("SendMessage", hashChatId, text);

  // Ждём newMessage от сервера (подтверждение)
  // Ждём второй newMessage (бот, status=Answering)
  // Далее поток событий updateStatus → stepStarted → messagePartAdded → ...
}
```

### 8.4 Восстановление после переподключения

```typescript
connection.onreconnected(async () => {
  // Переподписаться на группу чата
  await connection.invoke("JoinChatGroup", hashChatId);

  // Загрузить актуальные сообщения через REST
  const result = await fetchMessages(hashChatId, 1, 20);
  replaceMessages(result.items);
});
```
