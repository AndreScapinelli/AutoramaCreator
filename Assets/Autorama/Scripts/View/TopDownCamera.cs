using UnityEngine;
using UnityEngine.InputSystem;

namespace Autorama
{
    // Duas vistas, com transição suave (tecla V):
    // - de cima, ortográfica: arrastar com o botão direito ou do meio move a vista; a roda dá zoom no ponto do mouse;
    // - 3D inclinada, em perspectiva: botão direito gira em volta da pista, o do meio move, a roda aproxima.
    [RequireComponent(typeof(Camera))]
    public class TopDownCamera : MonoBehaviour
    {
        public enum RaceViewMode
        {
            Atual = 0,
            ThirdPerson = 2,        // "Perseguição"
            FirstPerson = 4,        // dentro do carrinho; quando ele roda ou sai da pista, corta para ThirdPerson
            Tv = 5,                 // "Transmissão de TV"
            TopFollow = 6,          // "De cima": a 3D do construtor, centrada nos carrinhos dos jogadores
            // 1 (3D) e 3 (Dinâmica) saíram: o RaceController troca esses valores salvos por Tv.
        }

        // "Primeira pessoa": o carrinho entra em "rodando" quando a derrapagem passa de SpinIn (ou está fora do trilho),
        // e volta à primeira pessoa quando está no trilho com derrapagem abaixo de SpinOut (histerese, sem piscar).
        // Derrapagem 0,75 ≈ 25° de guinada visível (YawMax 38° × slip^1,4); 0,3 cortava com só ~9°.
        const float SpinIn = 0.75f, SpinOut = 0.25f;
        readonly bool[] spun = new bool[RaceSim.MaxCars];
        readonly bool[] offSlot = new bool[RaceSim.MaxCars];   // fora do trilho de verdade (a Perseguição só segura o rumo aí)
        float userZoom = 1f;                                   // roda do mouse na Perseguição, na primeira pessoa (cai na Perseguição) e na TV
        const float UserZoomMin = 0.5f, UserZoomMax = 2f;
        Vector3 fpFwd; bool fpReady;                           // primeira pessoa: direção suavizada pelo trilho
        float fpFov;
        const float FpTurnRate = 8f, FpLookAhead = 0.7f, FpFov0 = 68f, FpFovMax = 80f;
        const float FpUp = 0.24f, FpBack = 0.08f;              // câmera no capô: acima e um pouco atrás do centro
        float nearDefault = 0.3f;

        public float minSize = 2f, maxSize = 110f;     // a pista de 8 carros é 4× maior no mundo
        public float tiltPitch = 52f, fieldOfView = 32f;

        public bool Tilted { get; private set; }
        public bool IsTopView => blend <= 0.001f;      // réguas e células só fazem sentido na vista de cima
        public Camera Cam => cam;
        public RaceViewMode RaceMode { get; private set; } = RaceViewMode.Atual;
        public int ThirdPersonCar { get; private set; }

        Camera cam;
        Vector3 focus;                 // ponto da mesa no centro da vista
        float size = 11f;              // meia altura visível na vista de cima
        float yaw, pitch, distance = 25f;
        float blend;                   // 0 = de cima, 1 = 3D
        Vector3 dragOrigin;
        bool panning, orbiting;
        Vector2 lastMouse;
        readonly Vector3[] raceCarPos = new Vector3[RaceSim.MaxCars];
        readonly float[] raceCarHeading = new float[RaceSim.MaxCars];
        int raceCars = 2;            // carrinhos na pista (2 ou 4)
        bool hasRaceTargets;
        int focusCar = -1;           // carrinho que a vista dinâmica acompanha de perto; -1 enquadra todos

        float distanceScale = 1f;
        float trackScale = 1f;                                // TrackMath.Scale da pista (1, 2 ou 3)
        readonly Vector3[] raceAhead = new Vector3[RaceSim.MaxCars];        // ponto do trilho à frente de cada carrinho
        Rect trackRect; float trackTop;                       // contorno da pista (x, z) e a altura máxima
        Vector3[] tvSpots; int tvSpot = -1; float tvTime; Vector3 tvLook;

        const float ChaseBack = 3.4f, ChaseUp = 1.6f;         // no mundo (o carrinho não cresce com a pista): ~25° de cima
        const float ChaseLookAhead = 0.55f;                   // quanto o olhar vira para o trilho à frente (0 = rumo do trilho atrás)
        const float ChaseLookDist = 4f;                       // distância do ponto olhado à frente do carrinho (× distanceScale)
        const float ChaseTurnRate = 12f, ChasePosRate = 12f;
        // Andando, a câmera recua até ChaseSpeedBack a mais (na velocidade máxima), devagar (ChaseSpeedRate), e sobe junto: o ângulo fica o mesmo.
        const float ChaseSpeedBack = 0f, ChaseSpeedRate = 1.5f;     // 0: a câmera não recua com a velocidade (o enquadramento não muda)
        readonly float[] carSpeed01 = new float[RaceSim.MaxCars];   // v / velocidade máxima do carrinho, 0 fora do trilho
        const float ChaseZoom = 6f;                                 // graus de campo de visão a menos na velocidade máxima
        float chaseZoom;                                            // v/vmax suavizado, para o zoom
        float chaseExtra;                                           // recuo atual, suavizado
        const float TvMargin = 2f, TvFrame = 2.2f, TvHold = 2.5f, TvSwitch = 1.35f, TvLookRate = 8f;

        const float ThirdLookRate = 12f;      // suavização do ponto olhado
        Vector3 chaseFwd;                     // direção suavizada, no plano XZ
        Vector3 chaseLook;                    // ponto olhado suavizado
        Vector3 chaseOffset;                  // câmera − carrinho, suavizado (a velocidade não faz a câmera ficar para trás)
        bool chaseReady;                      // false = começa a seguir do zero (troca de modo ou de carrinho)

        // Câmera lateral do loop: a LoopSide células (× escala) do centro do anel, de lado, misturada com a de trás.
        const float LoopSide = 6f, LoopUp = 0.4f, LoopBlendRate = 4f, LoopLookCar = 0.5f;
        float loopW;                          // 0 = atrás do carrinho, 1 = de lado do loop
        float loopSign;                       // de que lado do loop (escolhido ao entrar, fixo até sair)
        bool loopSideSet;

        void Awake()
        {
            cam = GetComponent<Camera>();
            nearDefault = cam.nearClipPlane;
            focus = new Vector3(transform.position.x, 0f, transform.position.z);
            size = cam.orthographicSize;
            pitch = tiltPitch;
            maxSize = Mathf.Max(maxSize, 110f);           // a cena guarda o valor antigo (40): a pista de 6 não cabe nele
        }

        public void ToggleTilt() => Tilted = !Tilted;
        public void SetTilted(bool on) => Tilted = on;

        // Zoom pelos botões da barra do construtor (k < 1 aproxima): no centro da vista, como a roda.
        public void ZoomStep(float k)
        {
            if (Tilted) distance = Mathf.Clamp(distance * k, 4f, 300f);
            else size = Mathf.Clamp(size * k, minSize, maxSize);
        }

        public void SetRaceViewMode(RaceViewMode mode)
        {
            RaceMode = mode;
            tvSpot = -1;
            followReady = false;
            panning = orbiting = false;
            chaseReady = false;
            fpReady = false;
            if (cam != null) cam.nearClipPlane = nearDefault;
        }

        // Estado de um carrinho vindo da simulação: no trilho (OnSlot) e a derrapagem. Com histerese, marca "rodando".
        public void SetCarTrack(int k, bool onSlot, float slip, float speed01)
        {
            if (k < 0 || k >= spun.Length) return;
            carSpeed01[k] = speed01;
            offSlot[k] = !onSlot;
            if (!onSlot || slip >= SpinIn) spun[k] = true;
            else if (slip < SpinOut) spun[k] = false;
        }

        // A câmera mostra o interior deste carrinho? (só a primeira pessoa, e só do carrinho seguido)
        public bool InFirstPersonOf(int k) => RaceMode == RaceViewMode.FirstPerson && k == ThirdPersonCar && !spun[k];

        public void SetThirdPersonCar(int idx)
        {
            int k = Mathf.Clamp(idx, 0, raceCarPos.Length - 1);
            if (k != ThirdPersonCar) chaseReady = fpReady = false;
            ThirdPersonCar = k;
        }

        // Pista nova: contorno (x, z) em mundo, altura máxima e escala. Recalcula as câmeras da TV.
        public void SetTrackFrame(Rect r, float top, float scale)
        {
            trackRect = r; trackTop = top; trackScale = scale;
            tvSpots = null;
        }

        // Carrinhos que a "De cima" mantém na tela (os dos jogadores humanos; no online, só o seu).
        readonly bool[] followCar = new bool[RaceSim.MaxCars];
        public void SetFollowCars(bool[] mask) { for (int k = 0; k < followCar.Length; k++) followCar[k] = k < mask.Length && mask[k]; }

        public void SetCarAhead(int k, Vector3 p) { if (k >= 0 && k < raceAhead.Length) raceAhead[k] = p; }
        // Ponto do trilho atrás do carrinho: a Perseguição fica na corda trilho-atrás → carrinho, não no rumo do carro.
        readonly Vector3[] raceBehind = new Vector3[RaceSim.MaxCars];
        public void SetCarBehind(int k, Vector3 p) { if (k >= 0 && k < raceBehind.Length) raceBehind[k] = p; }

        // Loop perto do carrinho (seção 57): centro do anel e rumo da peça, para a Perseguição ir para o lado.
        readonly bool[] loopOn = new bool[RaceSim.MaxCars];
        readonly Vector3[] loopCenter = new Vector3[RaceSim.MaxCars];
        readonly float[] loopHeading = new float[RaceSim.MaxCars];
        public void SetCarLoop(int k, bool on, Vector3 center, float heading)
        {
            if (k < 0 || k >= loopOn.Length) return;
            loopOn[k] = on;
            if (on) { loopCenter[k] = center; loopHeading[k] = heading; }
        }

        // Rolamento do muro perto do carrinho (graus, com sinal; 0 fora do muro), para a Perseguição girar junto.
        readonly float[] wallOn = new float[RaceSim.MaxCars];
        const float WallCamK = 0.8f, WallBlendRate = 5f;
        float wallRoll;
        public void SetCarWall(int k, float roll) { if (k >= 0 && k < wallOn.Length) wallOn[k] = roll; }

        public void SetDistanceScale(float scale) => distanceScale = Mathf.Clamp(scale, 0.4f, 1.6f);

        // Posição e rumo dos carrinhos (count = 2 ou 4). focus: o que a vista dinâmica acompanha (-1 enquadra todos).
        public void SetRaceTargets(Vector3[] pos, float[] heading, int count, int focus = -1)
        {
            raceCars = Mathf.Clamp(count, 1, raceCarPos.Length);
            for (int k = 0; k < raceCars; k++) { raceCarPos[k] = pos[k]; raceCarHeading[k] = heading[k]; }
            focusCar = focus >= 0 && focus < raceCars ? focus : -1;
            hasRaceTargets = true;
        }

        // A pista foi empurrada na mesa: a vista anda junto, para nada pular na tela.
        public void Nudge(Vector2 cells) => focus += new Vector3(cells.x, 0f, cells.y);

        public Vector3 MouseOnTable() => ScreenOnTable(Pointer.current != null ? Pointer.current.position.ReadValue() : Vector2.zero);

        // Celular (docs/MOBILE.md, seção 110.3 do guia): dois dedos na mesa movem a vista e a pinça dá zoom (fora da corrida).
        // Na 3D, girar os dois dedos gira a vista (depois de TwistStart graus) e arrastar os dois para cima ou para baixo
        // muda a inclinação. O gesto se decide depois de GestureStart (fração da altura da tela): inclinar, ou
        // mover + zoom + girar; enquanto não decide, a 3D fica parada.
        public static bool TwoFingers;
        Vector2 pinchMid, gestA0, gestB0; float pinchDist, pinchAngle, gestAng0;
        enum Gesture { None, Free, Tilt }
        Gesture gesture;
        bool twisting;
        const float GestureStart = 0.012f, TwistStart = 12f, TiltPerScreen = 150f;
        void TouchInput()
        {
            var ts = Touchscreen.current;
            int n = 0; Vector2 a = default, b = default;
            if (ts != null)
                foreach (var t in ts.touches)
                    if (t.press.isPressed) { if (n == 0) a = t.position.ReadValue(); else if (n == 1) b = t.position.ReadValue(); n++; }
            bool was = TwoFingers;
            TwoFingers = n >= 2;
            if (!TwoFingers) return;
            Vector2 mid = (a + b) * 0.5f; float dist = Mathf.Max(1f, (a - b).magnitude);
            float angle = Mathf.Atan2(b.y - a.y, b.x - a.x) * Mathf.Rad2Deg;
            if (!was) { gesture = Gesture.None; twisting = false; gestA0 = a; gestB0 = b; gestAng0 = angle; }
            if (was)
            {
                bool autoFollow = RaceMode != RaceViewMode.Atual;
                float k = pinchDist / dist;
                if (autoFollow) { userZoom = Mathf.Clamp(userZoom * k, UserZoomMin, UserZoomMax); }
                else if (!Tilted)
                {
                    Vector3 before = ScreenOnTable(pinchMid);
                    size = Mathf.Clamp(size * k, minSize, maxSize);
                    Apply();
                    focus += before - ScreenOnTable(mid);
                    Apply();
                }
                else
                {
                    if (gesture == Gesture.None)
                    {
                        Vector2 da = a - gestA0, db = b - gestB0;
                        float h = Mathf.Max(1f, Screen.height);
                        if (Mathf.Max(da.magnitude, db.magnitude) > GestureStart * h)
                            gesture = da.y * db.y > 0f && Mathf.Abs(da.y) > 2f * Mathf.Abs(da.x) && Mathf.Abs(db.y) > 2f * Mathf.Abs(db.x)
                                      && Mathf.Abs(dist - (gestA0 - gestB0).magnitude) < 0.5f * Mathf.Min(Mathf.Abs(da.y), Mathf.Abs(db.y))
                                      ? Gesture.Tilt : Gesture.Free;
                    }
                    if (gesture == Gesture.Tilt)
                    {
                        // Para cima deita a vista (como o botão direito no PC); 85° é quase de cima.
                        pitch = Mathf.Clamp(pitch - (mid.y - pinchMid.y) / Mathf.Max(1f, Screen.height) * TiltPerScreen, 18f, 85f);
                        Apply();
                    }
                    else if (gesture == Gesture.Free)
                    {
                        // Conta o giro desde o começo do gesto; passou de TwistStart, gira só o que passou (sem pulo).
                        float dAng = Mathf.DeltaAngle(pinchAngle, angle), total = Mathf.DeltaAngle(gestAng0, angle);
                        if (!twisting && Mathf.Abs(total) > TwistStart) { twisting = true; dAng = total - Mathf.Sign(total) * TwistStart; }
                        Vector3 before = ScreenOnTable(pinchMid);
                        distance = Mathf.Clamp(distance * k, 4f, 300f);
                        if (twisting) yaw += dAng;          // anti-horário na tela: a mesa gira junto com os dedos
                        Apply();
                        focus += before - ScreenOnTable(mid);
                        Apply();
                    }
                }
            }
            pinchMid = mid; pinchDist = dist; pinchAngle = angle;
        }

        public Vector3 ScreenOnTable(Vector2 screen)
        {
            Ray ray = cam.ScreenPointToRay(screen);
            return new Plane(Vector3.up, Vector3.zero).Raycast(ray, out float enter) ? ray.GetPoint(enter) : focus;
        }

        // Enquadra um retângulo da mesa (x, z), deixando espaço para o painel da esquerda.
        // No celular em pé (docs/MOBILE.md) o painel é uma gaveta embaixo: bottomPanelPixels.
        public void Frame(Rect r, float leftPanelPixels = 0f, float bottomPanelPixels = 0f, float topPanelPixels = 0f)
        {
            float aspect = cam.aspect;
            float H = Mathf.Max(1f, Screen.height);
            float usable = Mathf.Clamp(1f - leftPanelPixels / Mathf.Max(1f, Screen.width), 0.3f, 1f);
            float usableV = Mathf.Clamp(1f - (bottomPanelPixels + topPanelPixels) / H, 0.3f, 1f);
            if (bottomPanelPixels + topPanelPixels > 0f) { r.xMin -= 0.6f; r.xMax += 0.6f; }      // celular: folga nas laterais
            size = Mathf.Clamp(Mathf.Max(r.height / 2f / usableV, r.width / 2f / (aspect * usable)) + 1.2f, minSize, maxSize);
            // Desloca o centro para a direita (ou para baixo), para a pista não ficar embaixo do painel.
            float shift = (1f - usable) * size * aspect;
            if (bottomPanelPixels + topPanelPixels > 0f) size = Mathf.Clamp(size / distanceScale, minSize, maxSize);     // celular: o Apply multiplica pelo distanceScale
            float shiftV = (bottomPanelPixels - topPanelPixels) / H * size * distanceScale;
            focus = new Vector3(r.center.x - shift, 0f, r.center.y - shiftV);
            // Na 3D, a distância que mostra a pista inteira.
            // A pista vista inclinada encurta na profundidade; a largura é que manda (com a tela mais larga que alta).
            float halfWidth = Mathf.Max(r.width * 0.5f / (aspect * usable), r.height * 0.5f / usableV) + 0.8f;
            distance = Mathf.Clamp(halfWidth / Mathf.Tan(fieldOfView * 0.5f * Mathf.Deg2Rad), 6f, 260f);
        }

        void Update()
        {
            TouchInput();
            var m = Mouse.current;
            var kb = Keyboard.current;
            bool allowTiltToggle = RaceMode == RaceViewMode.Atual;
            if (allowTiltToggle && kb != null && kb.vKey.wasPressedThisFrame && !BuilderPanel.IsTyping) ToggleTilt();
            if (m == null) return;
            if (RaceMode == RaceViewMode.TopFollow) { TopFollowInput(m); return; }

            bool autoFollow = RaceMode != RaceViewMode.Atual;

            Vector2 mouse = m.position.ReadValue();
            bool overUi = BuilderPanel.PointerOverUI(mouse);

            float scroll = m.scroll.ReadValue().y;
            // Corrida: a roda aproxima/afasta a câmera do quadro onde está o mouse (na tela dividida, cada um o seu).
            if (autoFollow && !overUi && Mathf.Abs(scroll) > 0.01f && cam.pixelRect.Contains(mouse))
                userZoom = Mathf.Clamp(userZoom * Mathf.Pow(0.9f, Mathf.Sign(scroll)), UserZoomMin, UserZoomMax);
            if (!overUi && !autoFollow && Mathf.Abs(scroll) > 0.01f)
            {
                float k = Mathf.Pow(0.9f, Mathf.Sign(scroll));
                if (Tilted) distance = Mathf.Clamp(distance * k, 4f, 300f);
                else
                {
                    Vector3 before = MouseOnTable();
                    size = Mathf.Clamp(size * k, minSize, maxSize);
                    Apply();
                    focus += before - MouseOnTable();         // mantém o ponto sob o mouse
                }
            }

            if (autoFollow) return;

            // Botão do meio sempre move a vista; o direito move na vista de cima e gira na 3D.
            bool right = m.rightButton.isPressed, middle = m.middleButton.isPressed;
            if ((m.rightButton.wasPressedThisFrame || m.middleButton.wasPressedThisFrame) && !overUi)
            {
                orbiting = Tilted && m.rightButton.wasPressedThisFrame;
                panning = !orbiting;
                dragOrigin = MouseOnTable();
                lastMouse = mouse;
            }
            if (!right && !middle) { panning = orbiting = false; }

            if (orbiting)
            {
                Vector2 d = mouse - lastMouse;
                yaw += d.x * 0.25f;
                pitch = Mathf.Clamp(pitch - d.y * 0.2f, 18f, 85f);
            }
            else if (panning)
            {
                focus += dragOrigin - MouseOnTable();
                Apply();
            }
            lastMouse = mouse;
        }

        // Depois de cada câmera se mover no quadro (as etiquetas de posição sobre os carros seguem a câmera, seção 54).
        public static event System.Action Moved;

        void LateUpdate()
        {
            LateMove();
            Moved?.Invoke();
        }

        void LateMove()
        {
            if (RaceMode == RaceViewMode.FirstPerson && hasRaceTargets)
            {
                if (spun[Mathf.Clamp(ThirdPersonCar, 0, raceCars - 1)]) { fpReady = false; ApplyThirdPerson(); }
                else ApplyFirstPerson();
                return;
            }
            if (RaceMode == RaceViewMode.ThirdPerson && hasRaceTargets)
            {
                ApplyThirdPerson();
                return;
            }
            if (RaceMode == RaceViewMode.Tv && hasRaceTargets)
            {
                ApplyTv();
                return;
            }
            if (RaceMode == RaceViewMode.TopFollow && hasRaceTargets)
            {
                ApplyTopFollow();
                return;
            }

            float targetBlend = Tilted ? 1f : 0f;
            blend = Mathf.MoveTowards(blend, targetBlend, Time.unscaledDeltaTime * 2.5f);
            Apply();
        }

        // "Perseguição": atrás e acima do carrinho (~25°), olhando para um ponto entre ele e o trilho à frente
        // (raceAhead), para a curva aparecer antes de chegar. Distâncias no mundo × distanceScale, sem a escala da
        // pista: o carrinho tem o mesmo tamanho em todas, e na pista de 6 ele sumia a 9,6 atrás.
        void ApplyThirdPerson()
        {
            int k = Mathf.Clamp(ThirdPersonCar, 0, raceCars - 1);
            float rad = raceCarHeading[k] * Mathf.Deg2Rad;
            Vector3 carFwd = new Vector3(Mathf.Cos(rad), 0f, Mathf.Sin(rad));
            float dt = Time.unscaledDeltaTime;
            float u = distanceScale * userZoom;
            bool off = offSlot[k];
            Vector3 car = raceCarPos[k];
            // Rumo da câmera: a corda do trilho (ponto atrás → carrinho). Nas curvas ela gira junto com a pista,
            // sem o balanço do rumo do carro nem da derrapagem.
            Vector3 chord = car - raceBehind[k]; chord.y = 0f;
            Vector3 trackFwd = chord.sqrMagnitude > 0.01f ? chord.normalized : carFwd;
            // Rodando (ou fora do trilho), o ponto à frente não vale: olha só para o carrinho.
            // O ponto olhado fica a ChaseLookDist (× distanceScale, como a câmera) à frente, puxado para o rumo do
            // trilho à frente: o ângulo de cima fica o mesmo em qualquer distância (~12°) e a curva aparece antes.
            Vector3 toAhead = raceAhead[k] - car; toAhead.y = 0f;
            Vector3 lookDir = toAhead.sqrMagnitude > 0.01f ? Vector3.Slerp(trackFwd, toAhead.normalized, ChaseLookAhead).normalized : trackFwd;
            Vector3 look = off ? car : car + lookDir * ChaseLookDist * u + Vector3.up * (raceAhead[k].y - car.y) * ChaseLookAhead;

            cam.nearClipPlane = nearDefault;
            float extraTarget = ChaseSpeedBack * carSpeed01[k];
            if (!chaseReady)
            {
                chaseFwd = trackFwd;
                chaseLook = look;
                chaseExtra = extraTarget;
                transform.position = car - trackFwd * (ChaseBack + chaseExtra) * u + Vector3.up * ChaseUp * (1f + chaseExtra / ChaseBack) * u;
                chaseOffset = transform.position - car;
                chaseReady = true;
            }
            chaseExtra = Mathf.Lerp(chaseExtra, extraTarget, 1f - Mathf.Exp(-ChaseSpeedRate * dt));

            // Rodando, a câmera segura o rumo e só acompanha a posição: o rodopio aparece, sem a tela girar.
            if (!off)
                chaseFwd = Vector3.Slerp(chaseFwd, trackFwd, 1f - Mathf.Exp(-ChaseTurnRate * dt)).normalized;

            chaseLook = Vector3.Lerp(chaseLook, look, 1f - Mathf.Exp(-ThirdLookRate * dt));
            Vector3 desired = car - chaseFwd * (ChaseBack + chaseExtra) * u + Vector3.up * ChaseUp * (1f + chaseExtra / ChaseBack) * u;
            Vector3 lookAt = chaseLook;

            // Muro (seção 99.x): o "acima" da câmera gira junto com a pista, WallCamK do rolamento, para o carrinho
            // aparecer de frente na parede e não de quina. Rodando, volta ao normal.
            wallRoll = Mathf.Lerp(wallRoll, off ? 0f : wallOn[k], 1f - Mathf.Exp(-WallBlendRate * dt));
            if (Mathf.Abs(wallRoll) > 0.1f)
            {
                float r = wallRoll * WallCamK * Mathf.Deg2Rad;
                Vector3 right = Vector3.Cross(Vector3.up, chaseFwd).normalized;
                Vector3 normal = Vector3.up * Mathf.Cos(r) - right * Mathf.Sin(r);
                float upAmt = ChaseUp * (1f + chaseExtra / ChaseBack) * u;
                desired += (normal - Vector3.up) * upAmt;
            }

            // Loop à frente: vai para o lado do anel, para o carrinho aparecer dando a volta.
            bool wantLoop = loopOn[k] && !off;
            if (wantLoop && !loopSideSet)
            {
                float hr = loopHeading[k] * Mathf.Deg2Rad;
                Vector3 n0 = new Vector3(-Mathf.Sin(hr), 0f, Mathf.Cos(hr));
                loopSign = Vector3.Dot(transform.position - loopCenter[k], n0) >= 0f ? 1f : -1f;   // o lado mais perto
                loopSideSet = true;
            }
            loopW = Mathf.Lerp(loopW, wantLoop ? 1f : 0f, 1f - Mathf.Exp(-LoopBlendRate * dt));
            if (!wantLoop && loopW < 0.01f) { loopW = 0f; loopSideSet = false; }
            if (loopW > 0f && loopSideSet)
            {
                float hr = loopHeading[k] * Mathf.Deg2Rad;
                Vector3 n = new Vector3(-Mathf.Sin(hr), 0f, Mathf.Cos(hr)) * loopSign;
                Vector3 c = loopCenter[k];
                Vector3 side = c + n * LoopSide * trackScale + Vector3.up * LoopUp * trackScale;
                desired = Vector3.Lerp(desired, side, loopW);
                lookAt = Vector3.Lerp(chaseLook, Vector3.Lerp(c, car, LoopLookCar), loopW);
            }
            chaseOffset = Vector3.Lerp(chaseOffset, desired - car, 1f - Mathf.Exp(-ChasePosRate * dt));
            transform.position = car + chaseOffset;
            transform.rotation = Quaternion.LookRotation((lookAt - transform.position).normalized, Vector3.up);

            cam.orthographic = false;
            // Zoom com a velocidade: o campo de visão fecha até ChaseZoom graus no máximo, devagar. A posição não muda.
            chaseZoom = Mathf.Lerp(chaseZoom, carSpeed01[k], 1f - Mathf.Exp(-ChaseSpeedRate * dt));
            cam.fieldOfView = 55f - ChaseZoom * chaseZoom;
        }

        // Câmera no capô: acima e um pouco atrás do centro do carrinho, olhando pelo trilho (corda atrás → carro, virada
        // FpLookAhead para o ponto à frente), suavizada: a curva aparece antes e o balanço da derrapagem não gira a tela.
        // Horizonte nivelado; campo de visão abre com a velocidade.
        void ApplyFirstPerson()
        {
            int k = Mathf.Clamp(ThirdPersonCar, 0, raceCars - 1);
            float rad = raceCarHeading[k] * Mathf.Deg2Rad;
            Vector3 carFwd = new Vector3(Mathf.Cos(rad), 0f, Mathf.Sin(rad));
            Vector3 car = raceCarPos[k];
            float dt = Time.unscaledDeltaTime;
            Vector3 chord = car - raceBehind[k]; chord.y = 0f;
            Vector3 trackFwd = chord.sqrMagnitude > 0.0001f ? chord.normalized : carFwd;
            Vector3 toAhead = raceAhead[k] - car; toAhead.y = 0f;
            Vector3 want = toAhead.sqrMagnitude > 0.01f ? Vector3.Slerp(trackFwd, toAhead.normalized, FpLookAhead).normalized : trackFwd;
            if (!fpReady) { fpFwd = want; fpFov = FpFov0; fpReady = true; }
            fpFwd = Vector3.Slerp(fpFwd, want, 1f - Mathf.Exp(-FpTurnRate * dt)).normalized;
            Vector3 eye = car - carFwd * FpBack + Vector3.up * FpUp;
            float rise = Mathf.Clamp(raceAhead[k].y - car.y, -1f, 1f) * 0.5f;
            Vector3 look = eye + fpFwd * 3f + Vector3.up * (rise - 0.25f);
            transform.SetPositionAndRotation(eye, Quaternion.LookRotation((look - eye).normalized, Vector3.up));
            fpFov = Mathf.Lerp(fpFov, Mathf.Lerp(FpFov0, FpFovMax, carSpeed01[k]), 1f - Mathf.Exp(-ChaseSpeedRate * dt));
            cam.orthographic = false;
            cam.fieldOfView = fpFov;
            cam.nearClipPlane = 0.02f;
        }

        // "Transmissão de TV": câmeras fixas em volta da mesa (4 cantos e o meio de cada lado, fora do contorno da
        // pista). Fica na câmera mais perto do carrinho seguido; troca (corte seco) quando outra está TvSwitch vezes
        // mais perto e a atual já ficou TvHold segundos. Gira e dá zoom (campo de visão) acompanhando o carrinho.
        void BuildTvSpots()
        {
            Rect r = trackRect;
            float m = TvMargin * trackScale + 0.08f * Mathf.Max(r.width, r.height);
            float h = trackTop + Mathf.Clamp(0.22f * Mathf.Max(r.width, r.height), 3f * trackScale, 14f * trackScale);
            float x0 = r.xMin - m, x1 = r.xMax + m, z0 = r.yMin - m, z1 = r.yMax + m, xm = r.center.x, zm = r.center.y;
            tvSpots = new[]
            {
                new Vector3(x0, h, z0), new Vector3(xm, h, z0), new Vector3(x1, h, z0), new Vector3(x1, h, zm),
                new Vector3(x1, h, z1), new Vector3(xm, h, z1), new Vector3(x0, h, z1), new Vector3(x0, h, zm),
            };
            tvSpot = -1;
            followReady = false;
        }

        void ApplyTv()
        {
            if (tvSpots == null) BuildTvSpots();
            int k = Mathf.Clamp(focusCar >= 0 ? focusCar : ThirdPersonCar, 0, raceCars - 1);
            Vector3 car = raceCarPos[k];
            float dt = Time.unscaledDeltaTime;

            int best = 0;
            for (int i = 1; i < tvSpots.Length; i++)
                if ((tvSpots[i] - car).sqrMagnitude < (tvSpots[best] - car).sqrMagnitude) best = i;
            tvTime += dt;
            bool cut = tvSpot < 0;
            if (!cut && best != tvSpot && tvTime >= TvHold)
                cut = Vector3.Distance(tvSpots[best], car) * TvSwitch < Vector3.Distance(tvSpots[tvSpot], car);
            if (cut) { tvSpot = best; tvTime = 0f; tvLook = car; }

            tvLook = Vector3.Lerp(tvLook, car, 1f - Mathf.Exp(-TvLookRate * dt));
            Vector3 eye = tvSpots[tvSpot];
            float dist = Vector3.Distance(eye, tvLook);
            float half = TvFrame * trackScale * distanceScale * userZoom;
            float fov = Mathf.Clamp(2f * Mathf.Atan(half / Mathf.Max(dist, 0.1f)) * Mathf.Rad2Deg, 8f, 60f);
            cam.orthographic = false;
            cam.nearClipPlane = nearDefault;
            cam.fieldOfView = cut ? fov : Mathf.Lerp(cam.fieldOfView, fov, 1f - Mathf.Exp(-4f * dt));
            transform.SetPositionAndRotation(eye, Quaternion.LookRotation((tvLook - eye).normalized, Vector3.up));
        }

        // "De cima" na corrida: a 3D do construtor (botão direito gira, roda aproxima), mas o centro é o meio dos
        // carrinhos de followCar, com lerp. A distância é a da roda, aumentada quando preciso para nenhum desses
        // carrinhos ficar fora da faixa livre da tela (placar em cima, painéis dos jogadores embaixo).
        const float FollowCenterRate = 10f, FollowOut = 8f, FollowIn = 1.5f;
        // Faixa livre do viewport (y de baixo para cima): fora dos HUDs. Na tela dividida, cada quadro tem a sua.
        Rect safe = Rect.MinMaxRect(0.06f, 0.24f, 0.94f, 0.90f);
        public void SetSafeArea(Rect r) => safe = r;
        float followYaw, followPitch = 52f, followDist = 14f, followDistNow = 14f;
        Vector3 followCenter; bool followReady;

        void TopFollowInput(Mouse m)
        {
            Vector2 mouse = m.position.ReadValue();
            // Na tela dividida, só a câmera do quadro onde está o mouse responde.
            bool overUi = BuilderPanel.PointerOverUI(mouse) || !cam.pixelRect.Contains(mouse);
            float scroll = m.scroll.ReadValue().y;
            if (!overUi && Mathf.Abs(scroll) > 0.01f)
                followDist = Mathf.Clamp(followDist * Mathf.Pow(0.9f, Mathf.Sign(scroll)), 3f, 120f);
            if (m.rightButton.wasPressedThisFrame && !overUi) orbiting = true;
            if (!m.rightButton.isPressed) orbiting = false;
            if (orbiting)
            {
                Vector2 d = mouse - lastMouse;
                followYaw += d.x * 0.25f;
                followPitch = Mathf.Clamp(followPitch - d.y * 0.2f, 18f, 89f);
            }
            lastMouse = mouse;
        }

        void ApplyTopFollow()
        {
            Vector3 lo = Vector3.zero, hi = Vector3.zero; int n = 0;
            for (int k = 0; k < raceCars; k++)
            {
                if (!followCar[k]) continue;
                lo = n == 0 ? raceCarPos[k] : Vector3.Min(lo, raceCarPos[k]);
                hi = n == 0 ? raceCarPos[k] : Vector3.Max(hi, raceCarPos[k]);
                n++;
            }
            if (n == 0) lo = hi = raceCarPos[0];
            Vector3 center = (lo + hi) * 0.5f;
            float dt = Time.unscaledDeltaTime;
            followCenter = followReady ? Vector3.Lerp(followCenter, center, 1f - Mathf.Exp(-FollowCenterRate * dt)) : center;

            cam.orthographic = false;
            cam.nearClipPlane = nearDefault;
            cam.fieldOfView = fieldOfView;
            var rot = Quaternion.Euler(followPitch, followYaw, 0f);
            // O centro aparece no meio da faixa livre, não no meio da tela: a câmera mira pelo raio dessa altura.
            float t = Mathf.Tan(fieldOfView * 0.5f * Mathf.Deg2Rad);
            Vector3 aim = rot * new Vector3(0f, ((safe.yMin + safe.yMax) - 1f) * t, 1f);

            // Menor distância (a partir da roda) em que todos os carrinhos seguidos ficam dentro da faixa livre.
            float need = followDist * trackScale;          // followDist em células: igual nas pistas de 2, 4 e 6
            for (int i = 0; i < 30; i++)
            {
                transform.SetPositionAndRotation(followCenter - aim * need, rot);
                if (AllFollowedInside()) break;
                need *= 1.12f;
            }
            if (!followReady) followDistNow = need;
            else followDistNow = Mathf.Lerp(followDistNow, need, 1f - Mathf.Exp(-(need > followDistNow ? FollowOut : FollowIn) * dt));
            followReady = true;
            transform.SetPositionAndRotation(followCenter - aim * followDistNow, rot);
        }

        bool AllFollowedInside()
        {
            for (int k = 0; k < raceCars; k++)
            {
                if (!followCar[k]) continue;
                Vector3 v = cam.WorldToViewportPoint(raceCarPos[k]);
                if (v.z <= 0f || !safe.Contains(new Vector2(v.x, v.y))) return false;
            }
            return true;
        }

        void Apply()
        {
            if (cam == null) return;
            if (blend <= 0.001f)
            {
                cam.orthographic = true;
                cam.orthographicSize = Mathf.Clamp(size * distanceScale, minSize, maxSize);
                transform.SetPositionAndRotation(focus + Vector3.up * 30f, Quaternion.Euler(90f, 0f, 0f));
                return;
            }
            // Transição: a perspectiva começa de cima, na distância que mostra a mesma área da vista ortográfica.
            float e = Mathf.SmoothStep(0f, 1f, blend);
            cam.orthographic = false;
            cam.fieldOfView = fieldOfView;
            float topDistance = size * distanceScale / Mathf.Tan(fieldOfView * 0.5f * Mathf.Deg2Rad);
            var rot = Quaternion.Euler(Mathf.Lerp(89.9f, pitch, e), Mathf.Lerp(0f, yaw, e), 0f);
            float d = Mathf.Lerp(topDistance, distance * distanceScale, e);
            transform.SetPositionAndRotation(focus - rot * Vector3.forward * d, rot);
        }
    }
}
