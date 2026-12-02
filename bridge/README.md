# TinyFlightBridge

Processo local que lê o MSFS 2020 via SimConnect, expõe telemetria por WebSocket, grava voos em SQLite e serve o EFB (`../efb/`), tudo na mesma porta (padrão `8383`, somente `127.0.0.1`).

## Rodar

Modo demo (sem simulador):

```powershell
dotnet run -- --demo
```

Depois abra http://127.0.0.1:8383.

Modo SimConnect (requer o SDK do MSFS):

```powershell
dotnet build -p:SimConnectDll="C:\MSFS SDK\SimConnect SDK\lib\managed\Microsoft.FlightSimulator.SimConnect.dll"
dotnet run
```

Confirme o caminho do `Microsoft.FlightSimulator.SimConnect.dll` na sua instalação do SDK. Sem essa propriedade, o projeto compila só com `--demo` ou `--replay`.

## Opções

| Opção | Efeito |
|---|---|
| `--demo` | voo sintético |
| `--replay arquivo.jsonl` | reproduz uma gravação (padrão: 1x, em loop) |
| `--speed 4` | velocidade da reprodução |
| `--record arquivo.jsonl` | grava tudo que é enviado ao EFB |
| `--port 9000` | porta HTTP/WebSocket |
| `--db caminho.db` | arquivo SQLite (padrão em `%LOCALAPPDATA%\TinyFlightCompanion`) |
| `--web caminho\efb` | pasta do EFB a servir (padrão: detectada subindo a partir do diretório atual) |

## Modo replay (sem simulador)

Grave um voo e reproduza depois:

```powershell
dotnet run -- --demo --record samples\meu_voo.jsonl
dotnet run -- --replay samples\meu_voo.jsonl --speed 4
```

`samples/demo_flight.jsonl` é uma gravação de exemplo de 8 segundos.

## API REST

| Método | Caminho | Descrição |
|---|---|---|
| GET | `/api/profiles` | lista perfis de aeronave |
| PUT | `/api/profiles/{título}` | cria ou substitui um perfil (corpo: JSON) |
| GET | `/api/flights` | lista voos com combustível usado |
| GET | `/api/flights/{id}/samples` | amostras de um voo |

Voos são registrados automaticamente: começam quando há fluxo de combustível e terminam após 60 s sem motores. Amostras são gravadas a cada 5 s. Voos abertos por queda do processo são fechados na próxima inicialização.

## Estrutura

- `src/Protocol.cs` — formato das mensagens (schema v2)
- `src/ITelemetrySource.cs` — contrato de fonte de dados
- `src/DemoTelemetrySource.cs` — voo sintético
- `src/Recording.cs` — gravação e reprodução (JSONL)
- `src/SimConnectTelemetrySource.cs` — leitura SimConnect (só com `SimConnectDll`)
- `src/Database.cs` — SQLite (perfis, voos, amostras)
- `src/FlightLogger.cs` — registro automático de voos
- `src/BridgeServer.cs` e `src/Api.cs` — WebSocket, arquivos estáticos e API REST
- `src/Program.cs` — ponto de entrada

## Status

- Modo demo, replay, API REST, persistência e servir o EFB: testados.
- Modo SimConnect: código escrito contra a API managed do SDK, **ainda não testado com o simulador**. Nomes de SimVars, unidades e assinaturas podem precisar de ajuste.
- Telemetria v2 com combustível por motor (`fuel_flow_gph`) e `on_ground`. A EFB ainda não mostra esses campos.
- Fechamento de voos órfãos não preenche o combustível final se não houver amostras.

Contrato de mensagens: ver [efb/README.md](../efb/README.md#msfs-2020-telemetry-connection).
