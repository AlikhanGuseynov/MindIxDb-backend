# ChatMessageProcessor: прикладное объяснение для frontend state-machine

## 1) Общая роль `ChatMessageProcessor`

`ChatMessageProcessor` — это серверный оркестратор диалога (runtime coordinator) для одного пользовательского сообщения.

Что он контролирует:
1. Сохранение user/bot сообщений, шагов (`MessageStep`) и частей ответа (`MessagePart`).
2. Выполнение плана шагов (обычный one-pass или agent-loop режим).
3. Публикацию SignalR-событий, по которым живёт UI (`newMessage`, `updateStatus`, `stepStarted`, `stepCompleted`, `messagePartAdded`, `updateMessage`).
4. В agent-loop: цикл `step -> observe -> controller decision (CONTINUE/REPLAN/ASK_USER/STOP)` + `FinalCheck` + финальный answer.

Что **не** его ответственность:
1. Низкоуровневое выполнение конкретной SQL/Chart/Explain логики (это `IActionHandler`).
2. Логика принятия решения контроллером (это `IAgentLoopController`).
3. Правила реплана операций (это `IReplanApplier`).
4. Финальная оценка completion (это `IAgentFinalCheckService`) и сборка финального текста (это `IAgentFinalAnswerBuilder`).

---

## 2) Полный жизненный цикл одного сообщения пользователя

### A. Вход и выбор runtime-ветки
1. Пользователь отправляет текст в чат (через SignalR hub, далее в `HandleUserMessageAsync`).
2. Сервер сохраняет user message (`Status=Success`) и пушит `newMessage`.
3. Сервер смотрит флаги:
   - `AgentLoop:Enabled=false` или rollout phase < 2 → legacy one-pass ветка.
   - `AgentLoop:Enabled=true` и rollout phase >= 2 → agent-loop ветка.

### B. Legacy one-pass (`GenerateBotReplyAsync`)
4. Создаётся bot message контейнер (`Status=Answering`) и отправляется `newMessage`.
5. Строится orchestration prompt, вызывается LLM, читается JSON `steps`.
6. Каждый step выполняется по очереди:
   - `updateStatus(running:<type>)`
   - `stepStarted`
   - execute
   - `stepCompleted` или Error part
   - `messagePartAdded` (Table/Chart/Text/Error)
7. После шагов бот-сообщение помечается `Success`, выбирается финальный `Answer`.
8. Отправляется `updateMessage`.

### C. Agent-loop (`GenerateBotReplyAgentLoopAsync`)
9. Создаётся bot message контейнер (`Answering`) и пушится `newMessage`.
10. Строится начальный `AgentExecutionState`:
   - `Goal`
   - `DoneCriteria`
   - `Plan + PlanStep`
   - пустые `StepResults`
11. Запускается loop до `maxIterations`:
   1) берётся следующий `Pending` step;
   2) выполняется step;
   3) формируется `AgentLoopStepResult` (включая `qualityFlags`, `metrics`, `llmPayload`);
   4) пересчитываются `DoneCriteria`;
   5) вызывается controller (`DecideAsync`) → решение:
      - `CONTINUE` → следующий шаг;
      - `REPLAN` → применяются replan ops, сохраняется новая версия плана;
      - `ASK_USER` → план в `Paused`, в чат уходит вопрос как `Text` part;
      - `STOP` → план в `Completed`, выход из loop.
12. Если `STOP` и включён final-check флаг, выполняется `FinalCheck` и сохраняется.
13. Формируется итоговый `botMessage.Answer`:
   - при `STOP` — через `FinalAnswerBuilder`;
   - при `ASK_USER` — текст вопроса к пользователю.
14. Отправляется `updateMessage`.

### D. Resume после ASK_USER
15. UI вызывает `ResumeMessage(...)` с `botMessageId` и вводом пользователя.
16. Сервер снимает paused-state (`ResumeAsync`), очищает pending question, делает план `Active`.
17. `ContinueAgentLoopAsync` доисполняет оставшиеся pending steps в том же bot message.
18. По завершению снова `updateMessage`.

---

## 3) Реальные состояния чата для frontend state machine

Ниже — состояния, которые фронту имеет смысл явно поддерживать.

## `IDLE`
- Когда: до отправки, либо после полного завершения предыдущего ответа.
- Можно: отправлять новый запрос.
- Нельзя: resume для не-paused сообщений.
- UI: input активен, кнопка send активна, спиннеров нет.

## `MESSAGE_SENT`
- Когда: после локальной отправки и до прихода bot `newMessage`.
- Можно: ждать серверные события.
- Нельзя: повторно отправлять тот же payload без anti-dup логики.
- UI: input можно оставить активным (продуктовое решение), у нового user bubble статус «sent».

## `BOT_ANSWERING`
- Когда: пришёл `newMessage` для bot со статусом `Answering`.
- Можно: слушать step/part события.
- Нельзя: считать ответ завершённым.
- UI: общий спиннер ответа, временный placeholder ответа.

## `EXECUTING_STEP`
- Когда: пришли `updateStatus` и/или `stepStarted`.
- Можно: отображать прогресс шагов.
- Нельзя: финализировать карточку сообщения.
- UI: timeline шагов, прогресс-индикатор по текущему step type.

## `REPLANNING`
- Когда: отдельного SignalR события нет; косвенно видно, что после шага появляются новые/изменённые pending steps и нет terminal update.
- Можно: обновлять внутреннюю модель плана по приходящим stepStarted/stepCompleted.
- Нельзя: показывать «ошибка» только по факту изменения плана.
- UI: badge «План обновлён» (неблокирующий), мягкая анимация пересборки шагов.

## `WAITING_FOR_USER`
- Когда: bot message остаётся `Answering`, а в parts добавлен `Text` с вопросом (ASK_USER path).
- Можно: отправить ответ через resume endpoint/hub-метод.
- Нельзя: считать это final answer.
- UI: input переключается в режим «Ответить на уточнение», выделить related step/question block.

## `FINALIZING`
- Когда: loop завершился `STOP` и сервер формирует итоговый answer.
- Можно: ждать `updateMessage`.
- Нельзя: преждевременно скрывать прогресс.
- UI: краткий финальный loader.

## `COMPLETED`
- Когда: пришёл `updateMessage`, и bot message имеет `Status=Success` + финальный `Answer`.
- Можно: продолжать диалог новым user message.
- Нельзя: отправлять resume для этого же bot message.
- UI: зафиксированный итог, доступ к таблицам/графикам/тексту.

## `ERROR`
- Когда: `updateMessage` с `Status=Failed` или Error part с terminal failure.
- Можно: отправить новый запрос.
- Нельзя: трактовать текущий ответ как валидный completed.
- UI: ошибка в карточке сообщения + retry CTA.

---

## 4) Как фронту реагировать на `StepResult`

Снаружи `StepResult` не прилетает напрямую как отдельный контракт, но его эффекты отражаются в:
- `stepStarted` / `stepCompleted`
- `messagePartAdded` (Table/Chart/Text/Error)
- финальном `updateMessage`.

### Типы результатов, которые реально видны в UI
1. **Text** (`Explain`, `Summarize`, `Answer`) → `MessagePart(Type=Text)`.
2. **Table** (`ExecuteSql`) → `MessagePart(Type=Table)` с `tableRef` (preview + resultId).
3. **Chart** (`BuildChart`) → `MessagePart(Type=Chart)` (+ иногда дополнительный Text).
4. **Error** (ошибка шага) → `MessagePart(Type=Error)`.

### Обычный результат vs `qualityFlags`
- Обычный результат: просто отрисовка parts.
- Результат с `qualityFlags` (например `TRUNCATED`, `AUTO_SUMMARY_APPLIED`, `EMPTY_RESULT`) напрямую в SignalR part не приходит, но влияет на controller-решения/финализацию.
- Практика для UI: ориентироваться на `tableRef.truncated`, на фактическое наличие данных и на системные тексты/статусы.

### `dataVolume = large`
- Для больших таблиц сервер:
  - ограничивает preview;
  - хранит full rows в `TableResult` (backend storage);
  - для LLM использует safe payload (summary/samples).
- UI обязан:
  1) показать только preview в сообщении;
  2) не пытаться рендерить все строки из message part;
  3) использовать `resultId` для отдельного ленивого просмотра, если такой endpoint есть в приложении.

---

## 5) REPLAN с точки зрения UI

### Как фронт узнаёт про REPLAN
В текущем контракте нет отдельного SignalR-события `replanned`.

Поэтому UI узнаёт косвенно:
1. После шага не наступает terminal completion.
2. Появляются/продолжают выполняться шаги, которые не совпадают с исходным ожиданием.
3. Происходит дальнейшая серия `stepStarted/stepCompleted` в том же bot message.

### Что происходит со старыми шагами
- На backend возможно `add/replace/skip/updateExpectedOutput` на уровне execution state.
- В пользовательском канале фронт видит только реально выполненные шаги и их parts.
- skipped/replaced не имеют отдельного user-facing event в текущем контракте.

### Нужно ли показывать, что план изменился
Да, лучше показывать мягко:
- бейдж «План уточнён системой»
- без error-стиля (это нормальный adaptive runtime).

### Подходящие визуальные подсказки
1. Неблокирующий toast/badge при обнаружении «расширившегося» step-sequence.
2. Анимация добавления новых шагов в timeline.
3. Сохранение уже завершённых шагов как immutable history.

---

## 6) Как работает ASK_USER

### Как фронт понимает, что чат ждёт ответ
Признаки в текущем контракте:
1. bot message остаётся в `Answering`.
2. Приходит `messagePartAdded` с `Type=Text`, где текст — уточняющий вопрос.
3. Нет terminal `Success` с финальным answer.

### Чем ASK_USER отличается от обычного bot текста
- Это не финальный ответ.
- Это блокирующий/неблокирующий вопрос внутри agent-loop.
- Следующее пользовательское действие должно быть `ResumeMessage(...)`, а не обычный новый параллельный flow для этого же bot message.

### Как связать ответ пользователя с `relatedStepId`
- В текстовом payload для ASK_USER сервер кладёт `stepId = decision.StepId`.
- Этот `stepId` можно хранить в UI как `relatedStepId` у question-block.
- При отправке resume в текущем API передаётся `botMessageId + text`; `relatedStepId` полезен UI-слою для локальной state-machine/визуального связывания, но backend в этом методе сейчас напрямую не принимает его.

### Что происходит после ответа
1. UI вызывает resume.
2. Backend переводит plan обратно в `Active`.
3. Backend продолжает pending steps (`ContinueAgentLoopAsync`).
4. UI снова получает step events/parts и затем terminal `updateMessage`.

---

## 7) Финал: `STOP` и `FinalCheck`

### Варианты завершения
Backend поддерживает статусы final-check:
1. `COMPLETE`
2. `PARTIAL`
3. `BLOCKED`

### Как фронт отображает
1. **COMPLETE** — обычный «готово», показать итог + evidence/parts.
2. **PARTIAL** — предупредить о неполноте (badge/notice), но показать итоговый текст.
3. **BLOCKED** — явный блокер-стейт (warning/error style), в тексте есть причина и запрос действия.

### Что считается финальным сообщением
- `updateMessage` для bot message со `Status=Success` и заполненным `Answer` (для STOP-пути — через `FinalAnswerBuilder`).

### Можно ли после STOP продолжать диалог
Да. STOP завершает **текущий** runtime-цикл одного bot message, но не закрывает чат. Новый user message запускает новый цикл.

---

## 8) Итоговая схема

```text
UserMessage
  -> ChatMessageProcessor.HandleUserMessageAsync
    -> persist user message + newMessage
    -> create bot container + newMessage
    -> (legacy one-pass OR agent-loop)

agent-loop:
  -> BuildInitialAgentState(Goal, DoneCriteria, Plan, Steps)
  -> loop:
       Step execution
         -> stepStarted / stepCompleted
         -> messagePartAdded (Table/Chart/Text/Error)
         -> StepResult (safe artifacts)
         -> ControllerDecision
            -> CONTINUE   -> next step
            -> REPLAN     -> apply ops, continue
            -> ASK_USER   -> plan paused, show question, wait resume
            -> STOP       -> FinalCheck -> FinalAnswer
  -> updateMessage (terminal)

resume path:
  -> ResumeMessage(botMessageId, userInput)
  -> ResumeAsync (plan Active)
  -> ContinueAgentLoopAsync
  -> updateMessage
```
