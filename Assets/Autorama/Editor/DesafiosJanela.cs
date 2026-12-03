using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Autorama
{
    // Autorama > Desafios > Desenhar pistas (seção 107): com o jogo no Play, mede a pista do construtor a cada mudança
    // (IA 150 na base do desafio, regra do fundo, destaques) e grava num dia de uma semana, trocando a que estava.
    public class DesafiosJanela : EditorWindow
    {
        static readonly string[] DiasNome = { "Seg", "Ter", "Qua", "Qui", "Sex (longa)", "Sáb", "Dom" };

        TrackBuilder tb;
        bool sujo = true; double mudouEm;
        string json;                       // a pista medida (para não medir de novo a mesma)
        DesafiosEditor.Info info;
        int semIdx, dia, trilho = 1;
        string msg;
        Vector2 rolagem;

        [MenuItem("Autorama/Desafios/Desenhar pistas…")]
        static void Abrir() => GetWindow<DesafiosJanela>(false, "Desafio · pistas");

        void OnEnable() => EditorApplication.update += Tick;
        void OnDisable() { EditorApplication.update -= Tick; Solta(); }

        void Solta() { if (tb != null) tb.Changed -= Mudou; tb = null; }
        void Mudou() { sujo = true; mudouEm = EditorApplication.timeSinceStartup; }

        void Tick()
        {
            if (!Application.isPlaying) { if (tb != null) { Solta(); Repaint(); } return; }
            if (tb == null)
            {
                tb = FindAnyObjectByType<TrackBuilder>();
                if (tb == null) return;
                tb.Changed += Mudou; Mudou();
            }
            // Mede meio segundo depois da última mudança (a IA de uma pista longa leva perto de 1 s).
            if (!sujo || EditorApplication.timeSinceStartup - mudouEm < 0.5) return;
            sujo = false;
            var s = tb.ToSave();
            string j = s.ToJson(false);
            if (j == json) return;
            json = j;
            info = DesafiosEditor.AnalisarPista(s, true, trilho - 1);
            Repaint();
        }

        List<string> Semanas()
        {
            var l = DesafiosEditor.LerCal().semanas.Select(w => w.semana).ToList();
            string w0 = Desafios.Semana(DateTime.UtcNow);
            for (int k = 0; k < 6; k++, w0 = Desafios.Deslocada(w0, 1)) if (!l.Contains(w0)) l.Add(w0);
            l.Sort(string.CompareOrdinal);
            return l;
        }

        void OnGUI()
        {
            rolagem = EditorGUILayout.BeginScrollView(rolagem);
            if (!Application.isPlaying || tb == null)
            {
                EditorGUILayout.HelpBox("Dê Play e monte a pista no construtor (2 faixas). No Editor o construtor é livre: todas as peças, mesa de 120, sem pagar. Esta janela mede a pista a cada peça.", MessageType.Info);
                if (GUILayout.Button("Conferir calendário")) Conferir();
                EditorGUILayout.EndScrollView();
                return;
            }

            // ---- a pista do construtor ----
            EditorGUILayout.LabelField("Pista no construtor", EditorStyles.boldLabel);
            var s = tb.ToSave();
            EditorGUILayout.LabelField("Nome", string.IsNullOrEmpty(s.nome) ? "(sem nome: dê um nome antes de gravar)" : s.nome);
            if (info == null) EditorGUILayout.LabelField("medindo…");
            else
            {
                EditorGUILayout.LabelField("Fecha / faixas", $"{(info.fecha ? "sim" : "NÃO")} · {info.faixas} faixas");
                EditorGUILayout.LabelField("Comprimento", $"{info.comprimento:0.0} células");
                EditorGUILayout.LabelField("Volta da IA 150", info.volta > 0 ? $"{info.volta:0.00} s{(info.completou ? "" : " (não completou 4 voltas)")}" : "—");
                if (info.voltaA > 0 && info.cruz % 2 == 1) EditorGUILayout.LabelField("Por trilho", $"{info.voltaA:0.00} / {info.voltaB:0.00} s");
                EditorGUILayout.LabelField("No fundo", info.fundoSai ? $"sai em {info.fundoT:0.0} s (ok)" : "NÃO SAI: a pista não pede nada do piloto");
                EditorGUILayout.LabelField("Destaques", info.destaques.Count > 0 ? string.Join(", ", info.destaques) : "nenhum (precisa de um)");
            }
            if (GUILayout.Button("Medir de novo")) { json = null; Mudou(); mudouEm = 0; }

            // ---- onde gravar ----
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Dia do desafio", EditorStyles.boldLabel);
            var sem = Semanas();
            string atual = Desafios.Semana(DateTime.UtcNow);
            if (semIdx == 0 && sem.Contains(atual)) semIdx = sem.IndexOf(atual);
            semIdx = Mathf.Clamp(EditorGUILayout.Popup("Semana", semIdx, sem.Select(x => Desafios.Mostra(x) + (x == atual ? " (atual)" : string.CompareOrdinal(x, atual) < 0 ? " (passada)" : "")).ToArray()), 0, sem.Count - 1);
            dia = EditorGUILayout.Popup("Dia", dia, DiasNome);
            int t2 = EditorGUILayout.Popup("Largada", trilho - 1, new[] { "trilho 1", "trilho 2" }) + 1;
            if (t2 != trilho) { trilho = t2; json = null; Mudou(); }
            string semana = sem[semIdx];
            var cal = DesafiosEditor.LerCal();
            var w = cal.semanas.Find(x => x.semana == semana);
            string hoje = w != null && w.pistas.Count > dia ? w.pistas[dia].pista : "";
            EditorGUILayout.LabelField("Pista do dia hoje", string.IsNullOrEmpty(hoje) ? "(vazio)" : hoje);

            // Avisos para este dia: faixa de tempo e destaque principal repetido na semana.
            var avisos = new List<string>();
            if (info != null && info.volta > 0)
            {
                if (dia == DesafiosEditor.Sexta && (info.volta < DesafiosEditor.LongaMin || info.volta > DesafiosEditor.LongaMax)) avisos.Add($"Sexta pede volta de {DesafiosEditor.LongaMin:0} a {DesafiosEditor.LongaMax:0} s.");
                if (dia != DesafiosEditor.Sexta && (info.volta < 3f || info.volta > 15f)) avisos.Add("Fora da sexta, a volta da IA fica de 3 a 15 s.");
            }
            if (info != null && info.destaques.Count > 0 && w != null)
            {
                string p0 = info.destaques[0];
                for (int d = 0; d < w.pistas.Count; d++)
                {
                    if (d == dia || string.IsNullOrEmpty(w.pistas[d].pista) || p0 == "cruzamento" || p0 == "inclinada") continue;
                    var o = DesafiosEditor.LerPista(w.pistas[d].pista);
                    var oi = o != null ? DesafiosEditor.AnalisarPista(o) : null;
                    if (oi != null && oi.destaques.Count > 0 && oi.destaques[0] == p0) avisos.Add($"Destaque principal ({p0}) igual ao de {DiasNome[d]} ({w.pistas[d].pista}).");
                }
            }
            bool aberta = string.CompareOrdinal(semana, atual) < 0 || semana == atual && dia < Desafios.DiasAbertos(DateTime.UtcNow);
            if (aberta) avisos.Add("Este dia já abriu: trocar a pista faz um placar novo e os tempos de quem correu somem.");
            foreach (var a in avisos) EditorGUILayout.HelpBox(a, MessageType.Warning);

            using (new EditorGUI.DisabledScope(info == null || !info.fecha || string.IsNullOrEmpty(s.nome)))
                if (GUILayout.Button($"Gravar em {DiasNome[dia]} · {Desafios.Mostra(semana)}")
                    && (!aberta && string.IsNullOrEmpty(hoje) || EditorUtility.DisplayDialog("Trocar a pista do dia", $"Trocar {(string.IsNullOrEmpty(hoje) ? "o dia vazio" : hoje)} por “{s.nome}”?" + (aberta ? "\n\nO dia já abriu: os tempos dele somem." : ""), "Trocar", "Cancelar")))
                    msg = DesafiosEditor.GravarNoDia(s, semana, dia, trilho);
            using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(hoje)))
                if (GUILayout.Button("Abrir a pista do dia no construtor"))
                {
                    var p = DesafiosEditor.LerPista(hoje);
                    if (p != null) { tb.Load(p); msg = $"{hoje} aberta no construtor."; }
                }
            if (GUILayout.Button("Conferir calendário")) Conferir();
            if (!string.IsNullOrEmpty(msg)) EditorGUILayout.HelpBox(msg, msg.StartsWith("ERRO") ? MessageType.Error : MessageType.Info);
            EditorGUILayout.EndScrollView();
        }

        void Conferir()
        {
            var (txt, erros) = DesafiosEditor.Conferir();
            msg = txt.Split('\n')[0] + " (detalhes no Console)";
            if (erros > 0) Debug.LogError(txt); else Debug.Log(txt);
        }
    }
}
