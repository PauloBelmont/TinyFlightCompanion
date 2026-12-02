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
- Modo SimConnect: código escrito contra a API managed do SDK, **ainda não testado com o simulador**. Variáveis em dois grupos: rápido (~6 Hz: posição, velocidades, solo) e lento (1 Hz: combustível, motores, título). Nomes de SimVars, unidades e assinaturas podem precisar de ajuste.
- Telemetria v2 com combustível por motor (`fuel_flow_gph`) e `on_ground`. A EFB ainda não mostra esses campos.
- Fechamento de voos órfãos não preenche o combustível final se não houver amostras.

Contrato de mensagens: ver [efb/README.md](../efb/README.md#msfs-2020-telemetry-connection).

## SimConnect remoto (simulador em outro PC)

Você pode rodar o MSFS em um PC e a bridge (e o EFB) em outro, por exemplo um notebook ou tablet na cabine. Como o SimConnect se comunica pela rede, faça isso:

1. No PC do simulador, edite `%AppData%\Microsoft Flight Simulator\SimConnect.xml` e, dentro de `<SimConnect.Comm>`, deixe a porta ativa com o endereço de escuta:
   ```xml
   <Address>0.0.0.0</Address>
   <Port>500</Port>
   ```
2. No PC da bridge, coloque um arquivo `SimConnect.cfg` ao lado do executável, com o IP do PC do simulador:
   ```ini
   [SimConnect]
   Protocol=IPv4
   Address=192.168.0.10
   Port=500
   ```
3. Rode a bridge normalmente. Para acessar o EFB de outro dispositivo, use o IP da bridge na porta 8383. Atenção: a bridge hoje escuta só em `127.0.0.1`, então acesso remoto ao EFB ainda não funciona.

Não testado nesta máquina. Confirme no seu ambiente.
