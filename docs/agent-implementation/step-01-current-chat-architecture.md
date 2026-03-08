# Step 01 — Current Chat Architecture Inventory

## PROJECT OVERVIEW

Backend is an ASP.NET Core API with JWT auth, SignalR chat hub, EF Core (AppDbContext), DI registrations for chat/AI orchestration services, and OpenTelemetry/Langfuse tracing.

Chat/AI services wired in DI include:

* IChatService
* IMessageService
* IChatMessageProcessor
* IPromptBuilder
* IAiProviderFactory
* IChatSummaryService
* ISqlExecutor
* IActionHandler implementations

Entities include chat and orchestration state:
Chats, Messages, MessageSteps, MessageParts, TableResults, ChatSummaries.

SignalR hub is exposed at:

/hubs/chat

## CHAT FLOW

User message entry:

ChatHub.SendMessage(hashChatId, text)

↓

ChatMessageProcessor.HandleUserMessageAsync

↓

Save user message

↓

Emit newMessage event

↓

Create bot placeholder message

↓

Build orchestration prompt

↓

Call LLM provider

↓

Parse JSON step plan

↓

Execute steps

↓

Emit step updates

↓

Emit MessageParts (table/chart/text)

↓

Finalize message and emit updateMessage

## ENTITIES

Chat
Message
MessagePart
MessageStep
TableResult
ChatSummary
SharedChatAccess

## SERVICES

ChatService
MessageService
ChatMessageProcessor
PromptBuilder
ChatSummaryService
DatabaseService

## AI / SQL COMPONENTS

IAiProviderFactory
OpenAiProvider
GeminiProvider
DeepSeekProvider

ExecuteSqlHandler
ExplainHandler
SummarizeHandler
AnswerHandler
BuildChartHandler

SqlExecutor
ConnectionStringBuilderFactory
PostgresQueryEngine

SchemaReaderFactory
PostgresSchemaReader

## EXECUTION PIPELINE

Current orchestration pipeline lives inside:

ChatMessageProcessor

Pipeline:

1 Save user message
2 Create bot message
3 Build prompt
4 Call LLM
5 Parse JSON steps
6 Execute IActionHandler
7 Persist step output
8 Emit message parts
9 Finalize answer

## UTILITIES

SqlGuard
TableDataCompactor
HashIdEncoder

## DATABASE INTERACTIONS

EF Core AppDbContext is used directly in services.

DbSets include:

Chats
Messages
MessageSteps
MessageParts
TableResults
ChatSummaries
SharedChatAccesses

## OBSERVATIONS

Two chat entry paths exist:

SignalR → full orchestration
REST → placeholder message only

Execution is step-based with IActionHandler dispatch.

LLM model used in orchestration is AiModel.Gpt41Mini.

Real-time events include:

newMessage
updateStatus
stepStarted
stepCompleted
messagePartAdded
updateMessage
