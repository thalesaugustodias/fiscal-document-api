# Fiscal Document API

[![CI](https://github.com/thalesaugustodias/fiscal-document-api/actions/workflows/ci.yml/badge.svg)](https://github.com/thalesaugustodias/fiscal-document-api/actions/workflows/ci.yml)

API em .NET 10 que recebe XMLs fiscais (NF-e, CT-e e NFS-e), valida e persiste os dados, publica um evento no RabbitMQ para cada documento e gera um resumo de forma assíncrona. É a solução de um desafio técnico para desenvolvedor .NET.

**Destaques**

- Idempotência garantida pelo banco, inclusive com envios simultâneos do mesmo XML.
- Outbox transacional: o documento e o evento são gravados juntos, e a API continua recebendo com o RabbitMQ fora do ar.
- Consumidor com retry exponencial, DLQ, reconexão e encerramento gracioso.
- Testes de integração contra PostgreSQL e RabbitMQ reais, incluindo queda do broker.

## Layouts suportados

| Documento | Layout aceito | Raiz aceita |
|---|---|---|
| NF-e | 4.00, modelo 55 | `nfeProc` ou `NFe` |
| CT-e | 4.00, modelo 57 | `cteProc` ou `CTe` |
| NFS-e | **Somente Padrão Nacional**, versões 1.x (`http://www.sped.fazenda.gov.br/nfse`) | `NFSe` |

**A NFS-e não tem suporte universal.** XMLs ABRASF e de layouts municipais próprios são recusados com `422 unsupported_layout`, em vez de interpretados de forma aproximada. O tipo é reconhecido pelo namespace e pela raiz do XML, nunca pelo nome do arquivo. Para incluir outro layout, implemente `IFiscalDocumentParser` e registre a classe em `AddDocumentUseCases`.

## Como executar

### Opção 1: tudo com Docker

```bash
cp .env.example .env
docker compose --profile app up --build
```

- Swagger: <http://localhost:8080/swagger> (em **Authorize**, use a chave de escrita do `.env`)
- Painel do RabbitMQ: <http://localhost:15672> (usuário `fiscal`, senha do `.env`)
- Encerrar: `docker compose --profile app down` (acrescente `--volumes` para apagar os dados)

### Opção 2: infraestrutura no Docker, aplicação com o SDK

Requer o SDK do .NET 10. Suba só o PostgreSQL e o RabbitMQ:

```bash
cp .env.example .env
docker compose up --detach
```

Depois carregue as variáveis e inicie a API e o Worker, **cada um em um terminal**:

```bash
# Linux e macOS
set -a; source .env; set +a
dotnet run --project src/FiscalDocuments.Api      # terminal 1
dotnet run --project src/FiscalDocuments.Worker   # terminal 2
```

```powershell
# Windows (PowerShell)
Get-Content .env | Where-Object { $_ -match '^\w+=' } | ForEach-Object {
  $name, $value = $_ -split '=', 2
  Set-Item "env:$name" $value.Trim('"')
}
dotnet run --project src/FiscalDocuments.Api      # terminal 1
dotnet run --project src/FiscalDocuments.Worker   # terminal 2
```

Sem Docker, aponte `ConnectionStrings__Database` e `RabbitMq__Uri` para instâncias próprias. O usuário do banco precisa poder criar tabelas no banco `fiscal`.

### Migrações

Em `Development` a API aplica as migrações ao iniciar (`Database__MigrateOnStartup`). Nos demais ambientes a opção vem desligada, e a aplicação é manual:

```bash
dotnet tool restore
dotnet ef database update --project src/FiscalDocuments.Infrastructure   # lê ConnectionStrings__Database
```

## Como testar

```bash
dotnet test
```

Os testes de integração usam Testcontainers e precisam do Docker em execução. Sem Docker, informe instâncias existentes; cada execução cria banco e filas próprios (o banco `fiscal_test_*` não é removido):

```bash
export TEST_POSTGRES="Host=localhost;Username=<usuario>;Password=<senha>;Database=postgres"   # exige permissão CREATEDB
export TEST_RABBITMQ="amqp://<usuario>:<senha>@localhost:5672/"
dotnet test
```

| Suíte | Testes | O que cobre |
|---|---:|---|
| Unitários | 67 | Parsers, validações, XXE, regras de domínio, casos de uso, filtros, criptografia |
| Integração | 31 | Endpoints, migrações, 20 envios simultâneos, Outbox, retry, DLQ, queda e retorno do broker |
| Arquitetura | 6 | Dependências entre camadas, visibilidade dos adaptadores, ausência de `async void` |

Cobertura de linhas, unindo testes unitários e de integração: **95,8%** (medida no CI em `Release`, sem as migrações geradas). Para medir:

```bash
dotnet test --settings coverage.runsettings --collect "XPlat Code Coverage" --results-directory TestResults
python3 scripts/coverage.py TestResults
```

Com o ambiente no ar, `API_KEY=<chave de escrita> scripts/smoke.sh` envia os três exemplos e confere os resumos.

### Testes manuais dos endpoints

[`docs/manual-tests.json`](docs/manual-tests.json) registra 62 chamadas HTTP a uma API e um Worker em execução, cobrindo todos os endpoints: requisição enviada, status esperado e resposta recebida. Para repetir, com o ambiente no ar e o banco vazio:

```bash
WRITER_KEY=<chave de escrita> READER_KEY=<chave de leitura> python3 scripts/manual_tests.py
```

### Teste de carga

[`load/documents.js`](load/documents.js) usa k6 e roda também no CI. Resultado da [execução 51360639400](https://github.com/thalesaugustodias/fiscal-document-api/actions/runs/51360639400): 20 usuários virtuais (5 por cenário, simultâneos) por 30 segundos, com API, Worker, PostgreSQL, RabbitMQ e k6 na mesma máquina `ubuntu-24.04` do GitHub.

| Cenário | Requisições | Vazão | Média | P95 | P99 | Erros |
|---|---:|---:|---:|---:|---:|---:|
| Envio de NF-e nova | 8.028 | 267/s | 18,4 ms | 30,5 ms | 39,1 ms | 0% |
| Reenvio de NF-e já recebida | 7.334 | 244/s | 20,1 ms | 33,6 ms | 43,5 ms | 0% |
| Consulta por id | 13.802 | 460/s | 10,8 ms | 19,6 ms | 25,5 ms | 0% |
| Listagem com filtros | 6.169 | 206/s | 24,1 ms | 41,3 ms | 53,7 ms | 0% |

Ao fim da carga, 4.178 documentos aguardavam resumo, e todos foram concluídos em cerca de 4 segundos. Sob carga, portanto, a ingestão é mais rápida que a publicação e o consumo dos eventos, e o Outbox e a fila absorvem a diferença. É uma referência curta em máquina compartilhada e banco quase vazio, não uma medida de capacidade.

```bash
k6 run -e API_KEY=<chave de escrita> load/documents.js
```

## Endpoints

Todas as rotas `/api` exigem o cabeçalho `X-Api-Key`.

| Método e rota | Chave | Descrição |
|---|---|---|
| `POST /api/v1/documents` | escrita | Recebe um XML em `multipart/form-data`, campo `file`, até 2 MB |
| `GET /api/v1/documents` | leitura | Lista com paginação, filtros e ordenação |
| `GET /api/v1/documents/{id}` | leitura | Detalhes do documento |
| `PUT /api/v1/documents/{id}` | escrita | Atualiza as anotações internas |
| `DELETE /api/v1/documents/{id}` | escrita | Exclusão lógica |
| `GET /api/v1/documents/{id}/processing-summary` | leitura | Resumo gerado pelo consumidor |
| `GET /api/v1/documents/{id}/xml` | escrita | XML original |
| `GET /health` e `GET /health/ready` | pública | Processo ativo; banco acessível e Outbox em dia |

**Filtros da listagem:** `issuedFrom` e `issuedTo` (`yyyy-MM-dd`, inclusivos, horário de Brasília), `cnpj` (emitente ou destinatário), `uf` (do emitente), `type`, `status`, `page`, `pageSize` (até 100), `sortBy` (`receivedAt`, `issuedAt`, `totalAmount`, `number`) e `sortDirection`.

### Exemplos

Os XMLs em [`samples/`](samples) são fictícios e sem valor fiscal. [`requests.http`](requests.http) traz as mesmas chamadas para o Visual Studio e o VS Code.

```bash
KEY=dev-writer-key-do-not-use-in-production

curl -H "X-Api-Key: $KEY" -F "file=@samples/nfe.xml" http://localhost:8080/api/v1/documents
```

```json
{
  "id": "01a2a35d-1b62-7112-9087-092e315f6d98",
  "type": "NFE",
  "fiscalKey": "35261111222333000181550010000010011123456789",
  "status": "Received",
  "receivedAt": "2026-12-23T14:45:17.794041+00:00",
  "duplicate": false
}
```

```bash
curl -H "X-Api-Key: $KEY" "http://localhost:8080/api/v1/documents?uf=SP&type=NFE&issuedFrom=2026-11-01&pageSize=10"
curl -H "X-Api-Key: $KEY" http://localhost:8080/api/v1/documents/<id>/processing-summary
```

```json
{
  "documentId": "01a2a35d-1b62-7112-9087-092e315f6d98",
  "eventId": "01a2a35d-1b62-7aab-bd94-1dd57eaabb81",
  "documentType": "NFE",
  "issuerCnpj": "11222333000181",
  "issuerName": "Comercial Exemplo Ltda",
  "issuedAt": "2026-11-10T17:30:00+00:00",
  "totalAmount": 1250.50,
  "result": "Success",
  "text": "NF-e nº 1001, série 1, emitente Comercial Exemplo Ltda (SP), valor total R$ 1.250,50; 2 item(ns), ICMS R$ 225,09.",
  "consumedAt": "2026-12-23T14:45:19.703921+00:00"
}
```

```bash
curl -X PUT -H "X-Api-Key: $KEY" -H "Content-Type: application/json" \
  -d '{"notes":"Conferido","internalReference":"PED-1","version":1}' http://localhost:8080/api/v1/documents/<id>
```

### Erros

Os erros seguem Problem Details (RFC 9457) e trazem `correlationId`. Os gerados pelas regras da aplicação trazem também um `code` estável:

| Status | Quando |
|---|---|
| 400 | XML malformado ou com DTD, arquivo vazio, filtro ou corpo inválido |
| 401 / 403 | Chave ausente ou inválida / chave de leitura em operação de escrita |
| 404 | Documento inexistente ou excluído; resumo ainda não gerado (`summary_not_available`) |
| 409 | `divergent_content`, `document_deleted` ou `version_conflict` |
| 413 / 415 | Arquivo acima do limite / extensão ou `Content-Type` não aceito |
| 422 | Layout não suportado ou campos fiscais ausentes ou inconsistentes |

## Arquitetura

```mermaid
flowchart LR
    C[Cliente] -->|XML| A[API]
    A -->|"1 transação: documento + XML cifrado + evento"| P[(PostgreSQL)]
    P -->|eventos pendentes| O["OutboxPublisher (na API)"]
    O -->|publica e aguarda confirmação| X{{exchange fiscal.documents}}
    X --> Q[fila summary]
    Q --> W[Worker]
    W -->|resumo + status Completed| P
    W -->|falha temporária| R[filas de espera com TTL]
    R -->|5s, 20s, 80s, 320s| Q
    W -->|inválida ou tentativas esgotadas| D[DLQ]
```

| Projeto | Responsabilidade | Depende de |
|---|---|---|
| `Domain` | Documento, resumo, CNPJ, chave de acesso e invariantes | — |
| `Application` | Casos de uso, parsers de XML, portas e contrato do evento | Domain |
| `Infrastructure` | EF Core, PostgreSQL, Outbox, RabbitMQ e criptografia | Application, Domain |
| `Api` | Endpoints, autenticação, erros e Swagger | Infrastructure (só na composição) |
| `Worker` | Processo que hospeda o consumidor | Infrastructure (só na composição) |

Os testes de arquitetura verificam essas dependências.

### Ingestão

1. Limite de tamanho, arquivo não vazio e extensão `.xml`.
2. Leitura com DTD proibido, sem resolução de entidades e com profundidade máxima de 64 níveis.
3. Escolha do parser pelo namespace e pela raiz.
4. Extração e validação: campos obrigatórios, dígitos verificadores do CNPJ e da chave, coerência entre a chave e o conteúdo e situação do protocolo.
5. Gravação de documento, XML cifrado e evento em uma única transação.
6. Resposta `201` com status `Received`. O status passa a `Completed` quando o Worker gera o resumo, ou a `Failed` se as tentativas se esgotarem.

### Por que PostgreSQL

Os filtros pedidos (data, CNPJ, UF, tipo) atuam sobre campos comuns e tipados. A idempotência depende de restrição única, e o Outbox, de uma transação entre tabelas. O PostgreSQL oferece tudo isso, e o `jsonb` acomoda o que muda entre os documentos. Acrescentar o MongoDB criaria um segundo armazenamento a manter consistente, sem ganho neste escopo.

| Tabela | Conteúdo |
|---|---|
| `fiscal_documents` | Dados comuns em colunas indexadas e particularidades de cada tipo em `details` (`jsonb`) |
| `document_contents` | XML original compactado e cifrado, fora do caminho das listagens |
| `outbox_messages` | Eventos a publicar e publicados |
| `processing_summaries` | Um resumo por documento |

Há índices para chave fiscal (único), emissão, recebimento, CNPJ do emitente, CNPJ do destinatário e UF. O XML fica no banco porque é pequeno e precisa ser gravado na mesma transação. Com volumes maiores, um armazenamento de objetos seria mais adequado.

### Idempotência

- **Identidade:** a chave fiscal (44 posições na NF-e e no CT-e, 50 na NFS-e Nacional), com índice único. A aplicação tenta inserir e trata a violação, sem consulta prévia; por isso não há condição de corrida.
- **Reenvio idêntico:** `200` com o documento existente e `duplicate: true`, sem novo evento. Assim o cliente pode repetir uma chamada após um timeout.
- **Mesma chave com conteúdo diferente:** `409`, sem substituir nada. A comparação usa o SHA-256 do XML sem comentários nem formatação. Por essa regra, enviar a `NFe` e depois a mesma nota em `nfeProc` também resulta em `409`.
- **Consumidor:** a chave primária do resumo é o id do documento, então uma mensagem repetida não tem efeito.

### Mensageria

A entrega é **pelo menos uma vez, com consumidor idempotente**. Não há promessa de *exactly-once*: se a API cair entre a confirmação do broker e o commit, o evento é republicado e a repetição é descartada no consumo.

- **Publicação:** o Outbox é lido com `FOR UPDATE SKIP LOCKED`, o que permite várias instâncias da API. Cada evento só é marcado como publicado após a confirmação do broker. Em falha, há novas tentativas com intervalo crescente, até 1 minuto.
- **Falha temporária** (por exemplo, banco indisponível): a mensagem vai para uma fila de espera com TTL e volta à principal após 5s, 20s, 80s e 320s. O ACK da original só ocorre depois de confirmada a cópia.
- **Falha permanente** (JSON inválido, versão desconhecida, documento inexistente): NACK e DLQ na primeira tentativa.
- **Tentativas esgotadas:** DLQ, e o documento fica com status `Failed`.
- **Reconexão:** contínua, com intervalo crescente até 30s. No encerramento, o Worker para de receber e aguarda até 20s as mensagens em andamento.

```json
{
  "eventId": "01a2a35d-1b62-7aab-bd94-1dd57eaabb81",
  "eventType": "FiscalDocument.Processed",
  "documentId": "01a2a35d-1b62-7112-9087-092e315f6d98",
  "documentType": "NFE",
  "occurredAt": "2026-12-23T14:45:17.794041+00:00",
  "version": 1,
  "correlationId": "dba374e6815245bdb3967194df8cfe6d"
}
```

O evento leva só identificadores; quem precisar de dados fiscais consulta a API com a própria chave.

## Dados sensíveis e segurança

- **Minimização:** se o destinatário é pessoa física, só o CPF mascarado fica nas colunas de consulta, e o nome não é extraído. Os dados completos existem apenas no XML cifrado.
- **Criptografia em repouso:** XML com AES-256-GCM, autenticado com o id do documento. A chave vem do ambiente, e o Worker não a recebe.
- **Acesso:** uma chave de leitura e uma de escrita, comparadas em tempo constante. A API não inicia sem chaves de pelo menos 32 caracteres. Cada acesso ao XML original é registrado em log.
- **Logs:** JSON estruturado com correlation id, sem XML, chave fiscal, CPF, nomes ou credenciais. O CNPJ aparece mascarado.
- **Respostas:** sem detalhes internos nos erros; cabeçalhos `no-store`, `nosniff`, `X-Frame-Options` e `Referrer-Policy`.
- **CORS:** não habilitado, pois não há front-end; navegadores de outras origens são bloqueados por padrão.
- **Segredos:** só por variáveis de ambiente. O `.env.example` contém valores de desenvolvimento, e o `.env` é ignorado pelo Git.

Premissas para produção: TLS terminado em um proxy, segredos em um cofre e criptografia de disco no banco.

## Outras decisões

- **Atualização restrita a `notes` e `internalReference`.** Os dados fiscais são os do documento autorizado; permitir editá-los criaria divergência com o XML. Campos desconhecidos são recusados com `400`. O campo `version` evita que uma edição sobrescreva outra.
- **Exclusão lógica.** Documentos fiscais têm prazo legal de guarda. O excluído some de todas as consultas, mas a chave continua reservada e o reenvio recebe `409`.
- **.NET 10 em vez do 11.** É a versão LTS vigente.
- **Sem MediatR, AutoMapper ou repositório genérico.** Os casos de uso são poucos e a injeção direta é mais fácil de seguir.
- **Shouldly no lugar do FluentAssertions,** cuja versão atual exige licença para uso comercial.
- **CNPJ alfanumérico** aceito, conforme o formato da Receita Federal.

## Limitações conhecidas

- A validação é estrutural e de consistência. **Não há validação contra os XSDs oficiais, da assinatura digital nem consulta à SEFAZ**; o sistema não atesta a autenticidade do documento.
- NFS-e: apenas o Padrão Nacional 1.x, e o dígito verificador da chave de 50 posições não é recalculado.
- NFC-e (modelo 65), CT-e OS, eventos (cancelamento, carta de correção) e emitentes pessoa física não são suportados.
- Um destinatário estrangeiro é aceito, mas não aparece nos dados estruturados.
- Não há rotação de chave de criptografia, limite de requisições nem limpeza de eventos já publicados.
- Mensagens na DLQ são reprocessadas manualmente, pelo painel do RabbitMQ.
- Ordenar por `totalAmount` ou `number` não usa índice.

## Com mais tempo

1. Validar os XSDs e a assinatura digital.
2. Suportar ABRASF 2.x e os eventos fiscais, atualizando o status do documento.
3. Trocar as chaves de API por OAuth 2.0 com escopos e trilha de auditoria por usuário.
4. Separar os dados por empresa (multi-tenant).
5. Adicionar OpenTelemetry, com métricas do Outbox e da DLQ.
6. Implementar rotação de chaves, política de retenção e limpeza do Outbox.
7. Paginar por cursor para volumes grandes.
