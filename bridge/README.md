# TinyFlightBridge

Processo local que lê o MSFS 2020 via SimConnect e expõe um WebSocket (`ws://127.0.0.1:8383`) consumido pelo `../efb/`.

## Rodar

Modo demo (sem simulador, para testar o EFB):

```bash
dotnet run -- --demo
```

Modo SimConnect (requer o SDK do MSFS):

```bash
dotnet build -p:SimConnectDll="C:\MSFS SDK\SimConnect SDK\lib\managed\Microsoft.FlightSimulator.SimConnect.dll"
dotnet run
```

Confirme o caminho do `Microsoft.FlightSimulator.SimConnect.dll` na sua instalação do SDK. Sem essa propriedade, o projeto compila só com `--demo`.

Porta alternativa: `--port 9000`, então abra o EFB com `?bridge=ws://127.0.0.1:9000`.

## Estrutura

- `src/Protocol.cs` — formato das mensagens (`telemetry` e `status`) usado pelo EFB
- `src/ITelemetrySource.cs` — contrato de fonte de dados
- `src/DemoTelemetrySource.cs` — voo sintético
- `src/SimConnectTelemetrySource.cs` — leitura SimConnect (só compilada com `SimConnectDll`)
- `src/BridgeServer.cs` — servidor WebSocket e broadcast
- `src/Program.cs` — ponto de entrada

## Status

- Modo demo: testado (WebSocket envia `status` e `telemetry` no formato do EFB).
- Modo SimConnect: código escrito contra a API managed do SDK, **ainda não testado com o simulador**. Pode precisar de ajustes em nomes de SimVars, unidades e assinaturas.
- Consumo de combustível (fluxo por motor) ainda não é enviado. Só o percentual de combustível.

Contrato de mensagens: ver [efb/README.md](../efb/README.md#msfs-2020-telemetry-connection).
