using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Simulation;

namespace RobotWin.Studio
{
    /// <summary>
    /// [egitim-projeleri] Step-by-step tutorials on the guide's card for the work areas the learning path does not walk
    /// through (Parça, Montaj, Analiz) and for each kind of physics (liquid, heat and steam, cloth, air, flexible bodies,
    /// a wire heated by its current): each opens its template, notices what it can (the page, the part, the run) and
    /// leaves what only the eye can check to "Yaptım, sonraki". The start page lists them with the learning path's levels.
    /// </summary>
    public partial class MainWindow
    {
        /// <summary>The tutorials: id, title, what it shows in a line, area.</summary>
        internal static readonly (string Id, string Title, string Line, string Area)[] Tutorials =
        {
            ("parca", "Parça modelleme", "Bir gövde, bir delik, kütlesi ve ağırlık merkezi", "Çalışma alanı"),
            ("montaj", "Montaj kurma", "İki parça, bir bağ, kalan serbestlik", "Çalışma alanı"),
            ("analiz", "Analiz ve render", "Bir koşunun gerilmesi, sıcaklığı ve raporu", "Çalışma alanı"),
            ("sivi", "Sıvı", "Servonun bardaktan döktüğü su", "Fizik"),
            ("isi", "Isı ve buhar", "Kaynayan su ve soğuk kapak", "Fizik"),
            ("kumas", "Kumaş", "Masa örtüsü ve rüzgârda bayrak", "Fizik"),
            ("hava", "Hava", "Düşen kâğıdın havayla yavaşlaması", "Fizik"),
            ("esnek", "Esnek gövdeler", "Eğilen cetvel ve ısınınca bükülen bimetal", "Fizik"),
            ("tel", "Akımla ısınan tel", "Kızaran tel, kopma anı ve ark", "Fizik"),
        };

        /// <summary>Starts a tutorial on the guide's card.</summary>
        public void StartTutorial(string id)
        {
            var t = Tutorials.FirstOrDefault(x => x.Id == id);
            if (t.Id == null) return;
            StartGuide(Lang.T("EĞİTİM") + " · " + Lang.T(t.Title).ToUpper(Lang.Culture), TutorialSteps(id));
        }

        private GuideStep RunStep(string text) => new GuideStep
        {
            Title = "Çalıştırın", Text = text, DoText = "Çalıştır", Do = RunWorld, Done = () => WorldRunning(0.3), Target = () => _world.RunButtonElement
        };

        private List<GuideStep> TutorialSteps(string id) => id switch
        {
            "parca" => new List<GuideStep>
            {
                GuidePage("model", "Parça sayfasına geçin", "3B parçalar bu sayfada çizilir; yeni bir parça gezginin + düğmesiyle de açılır."),
                new GuideStep
                {
                    Title = "Bir kutu ekleyin", Text = "Shift+A ile Ekle panelini açıp Kutu'yu seçin.",
                    DoText = "Ekle", Do = () => _model.AddPrimitiveForGuide(PrimitiveKind.Box), Done = () => _model.Editor.Doc.Objects.Count > 0
                },
                GuideSeen("Ölçülerini verin", "Kutuyu seçin; Özellikler'in Nesne sekmesinde genişliğini, derinliğini ve yüksekliğini yazın.",
                    () => _model.Editor.Doc.Objects.Any(o => o.Primitive is { Kind: PrimitiveKind.Box } b && PrimitiveSchema.Create(PrimitiveKind.Box).Values is { } plain && b.Values.Any(v => plain.TryGetValue(v.Key, out double was) && was != v.Value)), 4),
                GuideSeen("Bir delik açın", "Özellikler'in İşlemler sekmesinden Delik sihirbazı'nı açın, M4'ü seçip üst yüze tıklayın: delik Geçmiş panelinde bir özellik olarak durur; kapatıp açabilir, ölçüsünü değiştirebilirsiniz.",
                    () => _model.Editor.Doc.Objects.Any(o => o.Features is { } f && f.Any(x => x.Drill != null)), 3),
                GuideManual("Kütlesine bakın", "Malzemeyi seçin; Analiz sekmesinde kütle, hacim ve ağırlık merkezi yazar."),
                TutorialTask("Bir motor tutucu çizin: taban, dik bir kulak ve motorun dört vida deliği; kütlesini PLA ve alüminyumla karşılaştırın.")
            },
            "montaj" => new List<GuideStep>
            {
                new GuideStep
                {
                    Title = "Bir montaj açın", Text = "Gezginin + düğmesinden Montaj'ı seçin.",
                    DoText = "Aç", Do = () => NewWorld(new WorldDocument { Title = Lang.T("Montajım"), IsAssembly = true }), Done = () => W.ActiveWorld?.IsAssembly == true
                },
                new GuideStep
                {
                    Title = "İki parça koyun", Text = "Ekle panelinin Mekanik sekmesinden bir kutu ve bir silindir ekleyin: tıklayın ya da sahneye sürükleyin.",
                    DoText = "Koy", Done = () => W.ActiveWorld is { IsAssembly: true } w && w.Objects.Count >= 2,
                    Do = () =>
                    {
                        if (W.ActiveWorld is not { } w) return;
                        W.EditWorld(Lang.T("Parçalar eklendi"), () =>
                        {
                            var box = w.AddBody("box", 0.08, 0.08, 0.02, new WorldPose { Z = 0.01 });
                            box.Name = Lang.T("Taban");
                            box.IsStatic = true;
                            var pin = w.AddBody("cylinder", 0.01, 0.01, 0.06, new WorldPose { X = 0.1, Z = 0.03 });
                            pin.Name = Lang.T("Mil");
                        });
                    }
                },
                GuideSeen("Bir bağ kurun", "Şeritte Bağ kur'u seçin (H), tabanın üst yüzüne ve milin alt yüzüne tıklayın; panelde önerilen bağ seçili gelir, Ekle'ye basın.",
                    () => W.ActiveWorld?.Mates is { Count: > 0 }, 1.5, () => _world.MateButtonElement),
                GuideManual("Kalan serbestliğe bakın", "Milin üstündeki SD sayısı kaç yönde serbest kaldığını söyler; mili sürükleyin: yalnız serbest yönlerinde kayar."),
                GuideManual("Dünyada deneyin", "Şeridin sonundaki Dünyada dene (F5) montajı bir dünyaya koyar ve açar; bağlar orada eklem olur."),
                TutorialTask("Bir menteşe kurun: iki levha ve bir mil, eş eksenli ve yüz yüze bağlarla; levha yalnız mil çevresinde dönsün.")
            },
            "analiz" => new List<GuideStep>
            {
                GuideTemplate("servo-arm", "Servo kolu açın", "İki servolu bir kol: Arduino kodu kolu iki yana sallar."),
                new GuideStep
                {
                    Title = "Analizi açın", Text = "Render penceresini açın: Simülasyon › Render, ya da Ctrl+F5.",
                    DoText = "Aç", Do = () => _world.OpenRender(), Done = () => Application.Current.Windows.OfType<RobotWin.Studio.Analysis.RenderWindow>().Any()
                },
                GuideManual("Render edin", "Render al'a basın; bittiğinde parçalar gerilmelerine göre renklenir, zaman çubuğunda gezebilirsiniz."),
                GuideManual("Sıcaklığa geçin", "Renk listesinden sıcaklığı seçin: servoların ısınması aynı kayıttan görünür."),
                GuideManual("Raporu yazın", "HTML raporu düğmesi kaydın özetini, en büyük gerilmeyi, emniyet katsayısını ve sıcaklıkları bir belgeye yazar."),
                TutorialTask("Kol 2'nin malzemesini PLA'dan alüminyuma çevirip yeniden render edin; emniyet katsayısını ve servonun ısınmasını karşılaştırın.")
            },
            "sivi" => new List<GuideStep>
            {
                GuideTemplate("su-bardagi", "Su bardağını açın", "Bir servo dolu bardağı eğer, su öbür bardağa dökülür."),
                RunStep("▶ düğmesine basın: servo bardağı eğer."),
                GuideManual("Suyu izleyin", "Bardağın kenarından dökülen suyun akışına bakın: su parçacıklarla çözülür, öbür bardağa ya da masaya düşer."),
                TutorialTask("Servonun eğme hızını yarıya indirin ve dökülen suyun ne kadarının öbür bardağa ulaştığını karşılaştırın.")
            },
            "isi" => new List<GuideStep>
            {
                GuideTemplate("buhar-kapak", "Buhar şablonunu açın", "Isıtılan su kaynar; buharı üstteki soğuk kapağa yükselir."),
                RunStep("▶ düğmesine basın: su ısınmaya başlar."),
                GuideManual("Buharı izleyin", "Su ısındıkça buharlaşır; buhar yükselip soğuk kapağa ulaşır. Görünüm düğmesinin Kaplamalar listesindeki Buhar yoğunluğu onu renkle gösterir."),
                TutorialTask("Kapağın malzemesini değiştirin (alüminyum, cam) ve kapağın ısınmasını karşılaştırın.")
            },
            "kumas" => new List<GuideStep>
            {
                GuideTemplate("cloth", "Kumaş şablonunu açın", "Masaya serilen bir örtü ve rüzgârda dalgalanan bir bayrak."),
                RunStep("▶ düğmesine basın: örtü masaya düşer, bayrak dalgalanır."),
                GuideManual("Rüzgârı değiştirin", "Ekle panelinin Ortam sekmesinde rüzgârın hızını değiştirip yeniden çalıştırın: bayrağın dalgalanması değişir."),
                TutorialTask("Örtüyü daha ağır bir kumaşla değiştirin ve masanın kenarından sarkışını karşılaştırın.")
            },
            "hava" => new List<GuideStep>
            {
                GuideTemplate("kagit-dusurme", "Kâğıt düşürmeyi açın", "Bir A4 kâğıt havada bırakılır."),
                RunStep("▶ düğmesine basın: kâğıt düşer."),
                GuideManual("Düşüşü izleyin", "Hava direnci kâğıdı yavaşlatır; düşerken salınır ve kayar."),
                TutorialTask("Ortam › Yerçekimi'ni Ay'ınkine çevirip kâğıdın yere iniş süresini karşılaştırın.")
            },
            "esnek" => new List<GuideStep>
            {
                GuideTemplate("esnek-govdeler", "Esnek gövdeleri açın", "Cetvel, plaka, kemer ve bimetal şerit."),
                RunStep("▶ düğmesine basın: gövdeler eğilir ve titreşir."),
                GuideManual("Bimetale bakın", "Bimetal şerit ısınınca iki metalinin farklı genleşmesiyle bükülür."),
                TutorialTask("Cetvelin malzemesini değiştirin ve eğilmesini karşılaştırın.")
            },
            "tel" => new List<GuideStep>
            {
                GuideTemplate("kizaran-tel", "Kızaran tel şablonunu açın", "İnce bir bakır tel bir aküye bağlı."),
                RunStep("▶ düğmesine basın: tel ısınır."),
                GuideManual("Isınmayı izleyin", "Telin rengi sıcaklığıyla koyu kızıldan sarıya döner; eriyince kopar, uçlar arasında kısa bir ark yanar."),
                TutorialTask("Teli kalın bir kabloyla değiştirin: aynı akımda ne kadar ısındığını karşılaştırın.")
            },
            _ => new List<GuideStep>()
        };

        private GuideStep TutorialTask(string text) => new GuideStep { Title = "Kendi göreviniz", Text = text, DoText = "Bitir", Do = CloseGuide };

        /// <summary>
        /// [egitim-projeleri] --fault tutorials-e2e: every tutorial walked through the real app as the learning path's check
        /// does: each step the guide can see is done by its button and must be noticed done; the rest are listed.
        /// </summary>
        internal async void RunTutorialCheck(string logPath)
        {
            var log = new System.Text.StringBuilder();
            int failures = 0;
            try
            {
                foreach (var t in Tutorials)
                {
                    StartTutorial(t.Id);
                    _guideTimer?.Stop();
                    log.AppendLine(t.Title);
                    for (int i = 0; i < _guide.Count - 1; i++)
                    {
                        var step = _guide[_guideIndex];
                        if (step.Manual)
                        {
                            log.AppendLine($"  --   {i + 1}. {step.Title} (elle)");
                            NextGuideStep();
                            continue;
                        }

                        step.Do?.Invoke();
                        var start = DateTime.UtcNow;
                        while (!step.Done() && (DateTime.UtcNow - start).TotalSeconds < 45) await System.Threading.Tasks.Task.Delay(250);
                        bool ok = step.Done();
                        if (!ok) failures++;
                        log.AppendLine($"  {(ok ? "OK  " : "FAIL")} {i + 1}. {step.Title} ({(DateTime.UtcNow - start).TotalSeconds:F1} s)" + (ok ? string.Empty : " — " + W.Status));
                        if (_world.SimulationState.State != SimState.Stopped) _world.StopForCheck();
                        NextGuideStep();
                    }

                    foreach (var w in Application.Current.Windows.OfType<RobotWin.Studio.Analysis.RenderWindow>().ToList()) w.Close();
                }
            }
            catch (Exception ex)
            {
                failures++;
                log.AppendLine("FAIL beklenmeyen hata: " + ex);
            }

            CloseGuide();
            log.AppendLine(failures == 0 ? "TÜMÜ GEÇTİ" : failures + " HATA");
            System.IO.File.WriteAllText(logPath, log.ToString());
        }
    }
}
