using System;
using System.Collections.Generic;

namespace Autorama
{
    // Mensagens trocadas com o servidor de salas (servidor/servidor.js; seção "Campeonato online" do guia).
    // São JSON de uma linha com o tipo em "t". O JsonUtility não faz herança, então cada direção tem classes enxutas.

    // uid: o id fixo do jogador (jogador.json, ou "steam:<SteamID>"); vazio: cliente antigo
    [Serializable] public class NetPlayer { public string id, name, color, uid; public bool ready; public int elo, eloj; }   // elo/eloj: partida rápida (seção 89; 0 = sem Elo)

    // O segundo jogador do mesmo computador anda junto com a conexão do dono: id "<id>#2", nome "<nome> 2" (seção 44 do guia).
    public static class NetGuest
    {
        public const string Suffix = "#2";
        public static string Id(string owner) => owner + Suffix;
        public static bool Is(string id) => id != null && id.EndsWith(Suffix);
        public static string Name(string owner) => (owner ?? "").Length > 18 ? owner.Substring(0, 18) + " 2" : owner + " 2";
    }
    // secs: duração por tempo (0 = cliente antigo, vale 120) · tempo: o host escolheu "por tempo" · faixas: pista de 2 ou 4 carros
    [Serializable] public class NetStage { public string name, hash, json; public int laps, secs, faixas; public bool tempo; }   // json: a pista (TrackSave); o servidor só devolve o resumo

    [Serializable]
    public class NetRoom
    {
        public string code, name, host, state;            // host: id do jogador que manda na sala
        public bool pub;
        public bool mm;                                   // sala da partida rápida (seção 62)
        public int max;
        public List<NetPlayer> players = new List<NetPlayer>();
        public List<NetStage> stages = new List<NetStage>();
        public NetPlayer Player(string id) => players.Find(p => p.id == id);
    }

    [Serializable] public class NetListed { public string code, name, host; public int players, max, stages; }
    // Partida rápida: as pistas na disputa (nome e de quem) e a sorteada (índice).
    [Serializable] public class NetMMTrack { public string name, by; }
    [Serializable] public class NetMM { public List<NetMMTrack> tracks = new List<NetMMTrack>(); public int pick = -1; }
    [Serializable] public class NetChat { public bool sys; public string from, name, color, text; public long time; }
    [Serializable] public class NetRules { public float vmax, ramp, grip; public bool collide, byTime; public bool turbo = true; public int sorteio; public float reslot = 0.5f; }   // sorteio: seed das baterias (seção 45)   // byTime: campeonato por tempo (seção 26)

    // Um carrinho no snapshot: tudo o que o RaceSim guarda por carro. Os opcionais (voltas) usam −1 para "não tem".
    [Serializable]
    public class NetCar
    {
        public float s, v, hold, T, slip;
        public bool held, contact;
        public int side, mode;                              // mode: CarMode
        public int gp;                                      // nível do acelerador em % (1–100); 0 = cliente antigo, vale 100
        public float tb;                                    // turbo: carga do tanque (0–1)
        public bool bo;                                     // turbo: botão apertado
        public float fx, fy, fvx, fvy, flyH, flyW, flyZ;    // fora da pista
        public float bx, by, backH, backY, backT;           // voltando ao trilho
        public bool ar;                                     // no ar depois do salto (seção 42)
        public float ay, avy;                               // altura e velocidade vertical no ar
        public float exitS, lapStart, hitFx;
        public int cross, laps, offs, hits;
        public float lastLap = -1f, best = -1f, finish = -1f;
        public int lane, cb;                                // corrida por tempo: trilho atual e ajuste das bandeiradas
        public bool ld;                                     // volta que pegou a troca de trilho
        public int ec, ea;                                  // eco do relógio do piloto (o ts do último "in") e há quantos ms o host o recebeu
    }

    // hi: a bateria do snapshot (ele só vale para quem está nela) · ph: RaceSim.Phase · t: relógio · w: vencedor (−1 ninguém)
    // sq: número do snapshot (sobe a cada envio do host; o atrasado é descartado). Vai pela rede em binário (NetSync.Encode).
    [Serializable] public class NetSnap { public int hi, ph, w, mi, sq; public float t, rt; public List<NetCar> cars = new List<NetCar>(); }   // mi: manche · rt: relógio guardado na troca
    [Serializable] public class NetHeatRes { public List<HeatResult> r = new List<HeatResult>(); }   // sync: o resultado de uma bateria (vazio: não salva)

    // Tudo o que o servidor manda: hello, joined, left, room, rooms, chat, error, pong, started, lobby, in, snap, ev, sync.
    [Serializable]
    public class NetMsg
    {
        public string t;
        public string you, code, text;                    // you: meu id (joined) · code/text: erro
        public bool sys;                                  // chat: aviso do servidor
        // suggested (visitante → host): uma pista sugerida (o remetente vem em from/name/color)
        public string track, hash, json;
        public int faixas;
        public string from, name, color;                  // chat · in: quem mandou
        public long time;
        public NetRoom room = new NetRoom();              // joined, room
        public List<NetListed> rooms = new List<NetListed>();
        public List<NetChat> chat = new List<NetChat>();  // joined: as últimas mensagens da sala
        // started: o campeonato (pilotos na ordem do rodízio, regras e as pistas com o JSON) · pistas: o desenho das etapas no lobby (só stages)
        public string title;
        public NetRules rules = new NetRules();
        public List<NetPlayer> pilots = new List<NetPlayer>();
        public List<NetStage> stages = new List<NetStage>();
        public NetMM mm = new NetMM();                    // started: o sorteio da partida rápida (vazio: campeonato normal)
        // mm: a fila em que estou (faixas; 0 = fora), quantos tem (n) de quantos precisa (need) e as pistas · mmq (também em rooms): quantos em cada fila (2, 4, 6, 8)
        public int n, need;
        public List<string> tracks = new List<string>();
        public List<int> mmq = new List<int>();
        public List<int> sizes = new List<int>();         // mm: os tamanhos em que estou na fila (seção 62.2)
        // in (visitante → host): o botão e o contador de "recolocar"
        public bool held;
        public int re;
        public int pz;                                    // in: contador do P (pausa; seção 53) · ev pause: 1 pausado, 0 voltando
        public string by;                                 // ev pause: o id de quem pausou
        public int gp;                                    // in: nível do acelerador em % (0 = cliente antigo, vale 100)
        public bool tb;                                   // in: turbo apertado
        public int ts;                                    // in: o relógio do visitante, em ms (volta no snapshot: latência)
        public bool g;                                    // in (Steam, visitante → host): o botão é do segundo jogador do computador
        public int car, cs;                               // in: ajuste do carro escolhido (CarPick.Code; 0 = não é escolha) na etapa cs (seção 48)
        public List<int> cars = new List<int>();          // ev cars / sync: o ajuste de cada piloto (CarPick.Code), na ordem dos pilotos
        // snap / ev (host → todos)
        public string b;                                  // snap: o snapshot em binário, base64 (NetSync.Decode)
        public string k;                                  // ev: res (resultado salvo) · reset (bateria de novo) · sync (o campeonato inteiro)
        public int hi;                                    // ev: índice da bateria
        public List<HeatResult> heatRes = new List<HeatResult>();
        public List<NetHeatRes> heats = new List<NetHeatRes>();   // ev sync: o resultado de cada bateria (com title, rules, pilots e stages se foi pedido)
    }

    // O que o cliente manda.
    [Serializable]
    public class NetOut
    {
        public string t, name, roomName, code, color, text;
        public string uid;                                // create/join: o id fixo do jogador (jogador.json)
        public bool pub, ready, held, collide, byTime;
        public bool turbo = true;                         // start: turbo ligado (regra da sala, como a colisão)
        public int re, ver;                               // ver: versão do protocolo (hello)
        public int pz;                                    // in: contador do P (pausa; seção 53)
        public int sorteio;                               // start: seed do sorteio das baterias (todos montam igual)
        public int gp;                                    // in: nível do acelerador em % (1–100)
        public bool tb;                                   // in: turbo apertado
        public int ts;                                    // in: o meu relógio em ms (o host devolve no snapshot)
        public bool g;                                    // in/color: é do segundo jogador deste computador
        public bool on;                                   // guest: liga ou tira o segundo jogador
        public int car, cs;                               // in: ajuste do carro escolhido (CarPick.Code; 0 = não é escolha) na etapa cs (seção 48)
        public float vmax, ramp, grip, reslot = 0.5f;                    // start: as regras (os ajustes da aba Corrida do host)
        public string track, hash, json;                  // suggest: a pista que o visitante sugere ao host (nome, identidade e o JSON)
        public int faixas;                                // suggest: 2 ou 4 carros
        public int elo, eloj;                             // mm: o meu Elo e quantas partidas (seção 89)
        public List<NetStage> opts = new List<NetStage>();   // mm: uma pista (name, hash, json) para cada tamanho marcado (seção 62.2)
    }
    [Serializable] public class NetOutStages { public string t = "stages"; public List<NetStage> stages = new List<NetStage>(); }
    [Serializable] public class NetOutSnap { public string t = "snap"; public string b; }
    // to: só para um jogador (resposta ao sync); vazio: todos. Os outros campos vão só no sync.
    [Serializable]
    public class NetOutEv
    {
        public string t = "ev"; public string k, to; public int hi; public List<HeatResult> heatRes = new List<HeatResult>();
        public int pz; public string by;                  // pause: 1 pausado (por "by"), 0 voltando
        public string title; public NetRules rules; public List<NetPlayer> pilots = new List<NetPlayer>(); public List<NetStage> stages = new List<NetStage>();
        public List<NetHeatRes> heats = new List<NetHeatRes>();
        public List<int> cars = new List<int>();          // cars / sync: o ajuste de cada piloto; hi: a última etapa com a escolha fechada
    }
}
