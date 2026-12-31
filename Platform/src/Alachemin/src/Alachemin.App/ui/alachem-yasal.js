/* Alachemin'in yasal metinleri: KVKK aydınlatma, Gizlilik ve çerezler, Kullanım koşulları, Lisanslar.
   Şirket bilgisi SIRKET'te; boş bırakılan alanlar metinde gösterilmez (bilinmeyen bilgi uydurulmadı).
   SURUM değişirse yeni kayıtlar yeni sürümü onaylar: AccountClient.LegalVersion ve hesap sunucusundaki YasalSurum ile aynı olmalı. */
(() => {
  'use strict';
  const SURUM = '2026-12-06';
  const SIRKET = {
    unvan: 'ALACHEM Biyoteknoloji ve Endüstriyel Limited Şirketi',
    kisa: 'ALACHEM Biyoteknoloji ve Endüstriyel Ltd. Şti.',
    marka: 'ALACHEM',
    adres: '',          // merkez / tebligat adresi
    mersis: '',         // MERSİS numarası
    vergiDairesi: '',   // vergi dairesi
    vergiNo: '',        // vergi kimlik numarası
    sicil: '',          // ticaret sicil müdürlüğü ve numarası
    eposta: '',         // KVKK başvuruları ve genel iletişim e-postası
    kep: '',            // kayıtlı elektronik posta (KEP) adresi
    telefon: '',
    web: '',
  };

  const e = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  const tablo = (baslik, satirlar) => !satirlar.length ? '' : `<div class="yasal-tablo"><table><thead><tr>${baslik.map(b => `<th>${b}</th>`).join('')}</tr></thead><tbody>${
    satirlar.map(s => `<tr>${s.map(h => `<td>${h}</td>`).join('')}</tr>`).join('')}</tbody></table></div>`;
  const liste = a => `<ul>${a.map(x => `<li>${x}</li>`).join('')}</ul>`;
  const kimlik = () => [`<b>${e(SIRKET.unvan)}</b>`, SIRKET.mersis && `MERSİS ${e(SIRKET.mersis)}`, SIRKET.adres && e(SIRKET.adres)].filter(Boolean).join(', ');
  const iletisimYollari = () => [
    SIRKET.adres && `yazılı olarak <b>${e(SIRKET.adres)}</b> adresine`,
    SIRKET.kep && `kayıtlı elektronik posta ile <b>${e(SIRKET.kep)}</b> adresine`,
    SIRKET.eposta && `sistemimizde kayıtlı e-posta adresinizden <b>${e(SIRKET.eposta)}</b> adresine`,
  ].filter(Boolean);
  const siteda = ad => SIRKET.web ? `${e(SIRKET.marka)} web sitesindeki <a href="${e(SIRKET.web)}" target="_blank" rel="noopener">${ad}</a>` : `${e(SIRKET.marka)} kurumsal web sitesindeki <b>${ad}</b>`;
  const basvuruCumlesi = (P) => {
    const y = iletisimYollari();
    const yedek = P.basvuru || 'kullandığınız uygulamanın yöneticisi aracılığıyla şirketimize';
    return y.length ? `${y.join('; ')} ya da güvenli elektronik imza veya mobil imza ile` : yedek;
  };

  // ------------------------------------------------------------------ hesap
  const HESAP = {
    kisisel: P => ({
      veriler: [
        '<b>Kimlik ve iletişim:</b> kullanıcı adı, ad soyad; isteğe bağlı e-posta ve telefon.',
        '<b>Hesap güvenliği:</b> parolanın geri döndürülemez özeti (scrypt), oturum anahtarının özeti, giriş denemeleri.',
        '<b>İşlem güvenliği:</b> IP adresi, tarayıcı bilgisi, oturum açılış ve son kullanım zamanı, denetim kaydı (giriş, kayıt, yasal metin onayı, hesap işlemleri).',
      ],
      envanter: [
        ['Hesap ve profil (kullanıcı adı, ad, e-posta, telefon, tercihler)', `ALACHEM sunucusu, yalnız bu uygulamaya ayrılmış veritabanı`, 'Hesap kapatılana kadar. Kapatınca e-posta, telefon, profil ve tercihler silinir; kullanıcı adı ve ad denetim kayıtlarıyla birlikte ispat amacıyla saklanır.'],
        ['Oturumlar (anahtar özeti, IP, tarayıcı)', 'Aynı', '12 saat ("girişi hatırla" seçilirse 30 gün); 2 saat hareketsizlikte sona erer (hatırlanan oturum hariç).'],
        ['Giriş denemeleri', 'Aynı', '1 gün.'],
        ['Denetim kaydı ve yasal metin onayı', 'Aynı', 'Güvenlik ve ispat amacıyla zamanaşımı süreleri boyunca.'],
        ['Veritabanı yedekleri', 'Sunucu diski, erişimi kısıtlı yedek klasörü', 'Yönetici silene kadar.'],
      ],
      depolama: P.masaustu
        ? [[`${e(P.kod)}_oturum`, 'Oturum anahtarı; bilgisayarınızda Windows DPAPI ile şifreli', 'Giriş yaptığınızı tanımak', '30 gün; çıkışta silinir']]
        : [
          [`${e(P.kod)}_oturum`, 'Zorunlu çerez (HttpOnly, SameSite=Strict)', 'Giriş yaptığınızı tanımak', 'Tarayıcı kapanınca; "girişi hatırla" ile 30 gün'],
          [`ks-hatirla-${e(P.kod)}`, 'Yerel depolama', '"Beni hatırla" kutusundaki seçiminiz (işaretliyse 30 gün)', 'Siz silene kadar'],
        ],
      hesapNotu: `${e(P.ad)} hesabı yalnız bu uygulamaya aittir; ${e(SIRKET.marka)}'in diğer uygulamalarının hesap ve verileriyle birleştirilmez. Hesaplar, oturumlar ve kaydedilen veriler yalnız ${e(P.ad)}'in kendi yönetici hesabıyla, sunucu üzerinden yönetilir.`,
    }),
  };

  // ------------------------------------------------------------------ uygulama profilleri
  const PROFILLER = {
    alachemin: {
      ad: 'Alachemin', kod: 'alachemin', hesap: 'kisisel', masaustu: true, ic: false,
      tanim: 'oyun penceresindeki altyazıları ekran üzerinde okuyup Türkçeye çeviren, kaplama, OBS, TV ve sesli okuma ile gösteren masaüstü uygulaması',
      kisiler: 'uygulamayı kullanan bireysel kullanıcılar',
      basvuru: 'uygulamadaki <b>Ayarlar → Hata bildir</b> bölümüyle',
      veriler: [
        '<b>Ayarlar:</b> tema, dil, oyun profilleri, yakalanan pencerenin başlığı ve işlem adı, güncelleme adresi, yerel ağ tercihi.',
        '<b>Altyazı verisi:</b> ekranda okunan son 200 satır ve çevirileri, çeviri önbelleği, sözlük ve kütüphaneler.',
        '<b>Erişim anahtarları:</b> seçtiğiniz çeviri hizmetlerinin API anahtarları (Windows DPAPI ile yalnız sizin kullanıcı hesabınıza şifreli).',
        '<b>Günlük dosyası:</b> uygulama olayları (anahtarlar maskelenir).',
      ],
      yerel: 'Ekran görüntüleri dosyaya kaydedilmez, yalnız bellekte işlenir. Metin tanıma ve sesli okuma Windows\'un kendi bileşenleriyle bilgisayarınızda yapılır. Telemetri yoktur.',
      ekNot: 'Hesap isteğe bağlıdır; Uygulama hesapsız da tam çalışır. Giriş yaparsanız yalnız kişiselleştirmeniz (tema, dil, altyazı görünümü ve süresi, katman yeri, okuma alanları, kaynak pencere adı ve işlem adı, oyun adı ve profilleri, kısayollar, sesli okuma tercihleri) hesabınıza kaydedilir ve ayarı değiştirdiğinizde güncellenir. Çeviri motoru ve model ayarları, API anahtarları, sözlükler, kütüphane, çeviri geçmişi ve modeller hesaba kaydedilmez. Hesaptaki kişiselleştirmeyi Ayarlar → Hesap bölümünden silebilirsiniz. Ayrıca kişiselleştirme ayarlarınız ALACHEM sunucusundaki Alachemin veritabanına kopyalanabilir; geçmiş, sözlük, API anahtarları ve modeller kopyalanmaz.',
      amaclar: ['altyazıların tanınması, çevrilmesi ve gösterilmesi', 'ayarlarınızın ve çeviri geçmişinizin saklanması', 'giriş yaptıysanız kişiselleştirmenizin hesabınıza kaydedilmesi ve başka bilgisayarda geri getirilmesi'],
      envanter: [
        ['Ayarlar ve oyun profilleri', 'Bilgisayarınız, %LOCALAPPDATA%\\Alachemin', 'Siz değiştirene veya uygulamayı kaldırana kadar.'],
        ['Altyazı geçmişi', 'Aynı', 'Son 200 satır; uygulamadan temizlenebilir.'],
        ['Çeviri önbelleği', 'Aynı', 'Motor başına en çok 20.000 satır; en eskiler silinir.'],
        ['API anahtarları', 'Aynı (DPAPI ile şifreli)', 'Siz silene kadar.'],
        ['Günlük dosyası', 'Aynı', '1 MB\'ta döner, en çok 2 eski dosya tutulur.'],
        ['Hesaptaki kişiselleştirme (yalnız giriş yaptıysanız)', 'ALACHEM sunucusu, Alachemin veritabanı ve erişimi kısıtlı yedekleri', 'Her değişiklikte üzerine yazılır; siz silene veya hesabınızı kapatana kadar.'],
        ['Hesap özeti (kullanıcı adı, ad, son eşitleme zamanı)', 'Bilgisayarınız, %LOCALAPPDATA%\\Alachemin\\account.json', 'Çıkış yapana kadar.'],
        ['Kişiselleştirme kopyası (tema, dil, oyun profilleri, kaynak pencere ve işlem adı)', 'ALACHEM sunucusu, Alachemin veritabanı ve erişimi kısıtlı yedekleri', '10 dakikada bir güncellenir; ayar dosyası silinirse kayıt silinmiş olarak işaretlenir ve imha politikasına göre silinir.'],
      ],
      depolama: [['alachemin.view, alachemin.customArea', 'Yerel depolama (uygulama içi)', 'Görünüm ve özel alan tercihleri', 'Siz silene kadar']],
      ucuncu: [
        ['Seçtiğiniz çeviri hizmeti: DeepL, Google Gemini, Anthropic Claude veya OpenAI uyumlu bir hizmet', 'Yalnız o hizmeti seçip kendi anahtarınızı girdiyseniz, her çeviride', 'Çevrilecek satır, konuşmacı ve oyun adı, sözlük terimleri ve önceki birkaç satır; doğrudan bilgisayarınızdan gider, ALACHEM\'e uğramaz', 'Yurt dışı'],
        ['GitHub', 'Yeni sürüm denetlenirken ve indirilirken; hata bildirirseniz açılan sayfada', 'Denetimde kişisel veri yok; bağlantı gereği IP adresi. Bildirimi siz okuyup kendi hesabınızla gönderirsiniz, sayfa herkese açıktır', 'Yurt dışı'],
        ['Hugging Face (huggingface.co)', 'Çevrimdışı model indirirken', 'Kişisel veri yok; bağlantı gereği IP adresi', 'Yurt dışı'],
      ],
      lisans: 'GNU GPL 3.0 ya da sonrası',
      lisanslar: [['.NET ve WPF (Microsoft)', 'MIT'], ['Microsoft Edge WebView2', 'Microsoft yazılım lisansı'], ['Diğer bileşenler', 'THIRD-PARTY-NOTICES.md']],
      lisansNotu: 'uygulamayla birlikte gelen bileşenlerin lisansları kurulum klasöründeki THIRD-PARTY-NOTICES.md dosyasındadır',
    },
  };

  // ------------------------------------------------------------------ bölümler
  function bolumlerOlustur(P) {
    const H = HESAP[P.hesap || 'yok'](P);
    const ad = e(P.ad), S = SIRKET, m = e(S.marka);
    const ust = `<p class="yasal-ust">Sürüm ${SURUM} · ${P.kod ? ad + ' · ' : ''}${e(S.kisa)}</p>`;
    const disHizmet = P.ucuncu?.length
      ? `${ad} bazı işlevler için dış hizmetlere bağlanır (ayrıntı: <b>Gizlilik ve çerezler</b> → Dış hizmetler). Bu bağlantılarda yalnız işlevin gerektirdiği en az veri gönderilir; bağlantının doğası gereği IP adresi karşı tarafa görünür.`
      : `${ad} kişisel veri gönderen bir dış hizmete bağlanmaz.`;
    const yurtdisi = P.ucuncu?.some(u => /Yurt dışı/.test(u[3]));

    return [
      {
        id: 'kvkk', baslik: 'KVKK aydınlatma metni', ozet: '6698 sayılı Kanun m.10',
        html: () => `${ust}
<h2>1. Veri sorumlusu</h2>
<p>${ad} ("Uygulama") aracılığıyla işlenen kişisel verilerin veri sorumlusu: ${kimlik()} ("${m}" veya "Şirket").</p>
<p>Bu metin, 6698 sayılı Kişisel Verilerin Korunması Kanunu ("KVKK") m.10 ve Aydınlatma Yükümlülüğünün Yerine Getirilmesinde Uyulacak Usul ve Esaslar Hakkında Tebliğ uyarınca, ${e(P.kisiler)} için hazırlanmıştır.</p>
<h2>2. İşlenen kişisel veri kategorileri</h2>
${liste([...H.veriler, ...(P.veriler || [])])}
${P.yerel ? `<p>${e(P.yerel)}</p>` : ''}${P.ekNot ? `<p>${e(P.ekNot)}</p>` : ''}
<p>Uygulamada özel nitelikli kişisel veri (sağlık, biyometrik, din, ceza mahkûmiyeti vb.) işlenmez; serbest metin alanlarına bu tür bilgi girilmemelidir.</p>
<h2>3. İşleme amaçları</h2>
${liste([
  P.hesap === 'ortak' ? 'kullanıcı hesaplarının açılması, kimlik doğrulama, yetkilendirme ve uygulama üyeliklerinin yönetimi' : P.hesap === 'kisisel' ? 'hesabın oluşturulması, kimlik doğrulama ve hesap yönetimi' : 'Uygulamanın kurulması ve çalıştırılması',
  ...(P.amaclar || []),
  'bilgi güvenliğinin sağlanması; yetkisiz erişim ve kötüye kullanımın önlenmesi (giriş deneme sınırı, denetim kaydı)',
  'hataların giderilmesi ve hizmetin geliştirilmesi',
  'hukuki yükümlülüklerin yerine getirilmesi, yetkili kurumların taleplerinin karşılanması ve olası uyuşmazlıklarda delil olarak kullanılması',
])}
<h2>4. Hukuki sebepler</h2>
<p>Kişisel verileriniz KVKK m.5/2 kapsamında; ${P.kanuni ? '<b>(a)</b> kanunlarda açıkça öngörülmesi (ticari ve mali kayıtların saklanması), ' : ''}<b>(c)</b> bir sözleşmenin kurulması veya ifasıyla doğrudan ilgili olması (${P.ic ? 'iş ilişkisi ve şirket içi hizmet' : 'uygulama hizmeti'}), <b>(ç)</b> veri sorumlusunun hukuki yükümlülüğünü yerine getirebilmesi, <b>(e)</b> bir hakkın tesisi, kullanılması veya korunması ve <b>(f)</b> temel hak ve özgürlüklerinize zarar vermemek kaydıyla meşru menfaat (bilgi güvenliği, hata giderme, iş süreçlerinin izlenebilirliği) hukuki sebeplerine dayanılarak işlenir. Açık rızanıza dayanan bir işleme yapılmaz.</p>
<h2>5. Toplama yöntemi</h2>
<p>Veriler; ${P.hesap === 'yok' ? 'Uygulamaya' : 'hesap ve kayıt formları ile Uygulamaya'} girdiğiniz bilgiler, yüklediğiniz dosyalar ve bağlantı sırasında otomatik oluşan kayıtlar (IP adresi, tarayıcı bilgisi, işlem zamanları) aracılığıyla, tamamen veya kısmen otomatik yollarla elektronik ortamda toplanır.</p>
<h2>6. Aktarım</h2>
<p>Kişisel verileriniz satılmaz; reklam, pazarlama veya profil çıkarma amacıyla paylaşılmaz. Veriler ${m}'in kendi yönettiği sunucularda tutulur. Kanuni zorunluluk hâlinde yetkili kamu kurum ve kuruluşlarına, hukuki uyuşmazlıklarda yargı mercilerine ve hukuk danışmanlarına, KVKK m.8 ve m.9'daki şartlara uygun olarak aktarılabilir.</p>
<p>${disHizmet}${yurtdisi ? ' Yurt dışındaki hizmetlere yapılan bağlantılarda KVKK m.9 hükümlerine uyulur; kimlik ve iletişim verileriniz yurt dışına aktarılmaz.' : ''}</p>
<h2>7. Saklama süresi</h2>
<p>Veriler, işleme amacının gerektirdiği ve ilgili mevzuatta öngörülen süre kadar saklanır; süre bitince ${siteda("Saklama ve imha politikası")}na göre silinir, yok edilir veya anonim hâle getirilir. Kayıt bazında süreler <b>Gizlilik ve çerezler</b> bölümündedir.</p>
<h2>8. KVKK m.11 kapsamındaki haklarınız</h2>
<p>Şirketimize başvurarak kişisel verilerinizin işlenip işlenmediğini öğrenme, işlenmişse bilgi talep etme, işlenme amacını ve amacına uygun kullanılıp kullanılmadığını öğrenme, yurt içinde veya yurt dışında aktarıldığı üçüncü kişileri bilme, eksik veya yanlış işlenmişse düzeltilmesini isteme, KVKK m.7 çerçevesinde silinmesini veya yok edilmesini isteme, bu işlemlerin aktarıldığı üçüncü kişilere bildirilmesini isteme, münhasıran otomatik sistemlerle analiz edilmesi sonucu aleyhinize bir sonuç çıkmasına itiraz etme ve kanuna aykırı işleme nedeniyle zarara uğramanız hâlinde zararın giderilmesini talep etme haklarına sahipsiniz.</p>
<p>Başvurunuzu Veri Sorumlusuna Başvuru Usul ve Esasları Hakkında Tebliğ'e uygun olarak ${basvuruCumlesi(P)} iletebilirsiniz (${siteda('başvuru formu')}nu kullanabilirsiniz). Başvurular niteliğine göre en kısa sürede ve en geç 30 gün içinde ücretsiz sonuçlandırılır; işlemin ayrıca bir maliyet gerektirmesi hâlinde Kişisel Verileri Koruma Kurulunca belirlenen tarifedeki ücret alınabilir.${P.hesap === 'kisisel' ? (P.masaustu ? ' Hesabınızı Uygulamadaki <b>Ayarlar → Hesap</b> bölümünden kendiniz kapatabilirsiniz; profil bilgilerinizin düzeltilmesini yukarıdaki yolla isteyebilirsiniz.' : ' Profil bilgilerinizi <b>Hesabım</b> sayfasından kendiniz düzeltebilir, hesabınızı aynı sayfadan kapatabilirsiniz.') : ''}</p>`,
      },
      {
        id: 'gizlilik', baslik: 'Gizlilik ve çerezler', ozet: 'Ne tutulur, ne kadar süre',
        html: () => `${ust}
<h2>Tutulan kayıtlar ve saklama süreleri</h2>
${tablo(['Kayıt', 'Nerede', 'Saklama süresi'], [...(P.hesapEnvanter || H.envanter), ...(P.envanter || [])]) || '<p>Bu uygulama kişisel veri içeren bir kayıt tutmaz.</p>'}
${(P.hesapNotu || H.hesapNotu) ? `<p>${P.hesapNotu || H.hesapNotu}</p>` : ''}
<h2>Çerezler ve yerel depolama</h2>
<p>Reklam, analitik, sosyal medya veya üçüncü taraf izleme çerezi <b>kullanılmaz</b>; yalnız hizmetin çalışması için zorunlu kayıtlar vardır (açık rıza gerektirmez):</p>
${tablo(['Ad', 'Tür', 'Amaç', 'Süre'], [...(P.hesapDepolama || H.depolama), ...(P.depolama || [])]) || '<p>Bu uygulama çerez veya yerel depolama kaydı kullanmaz.</p>'}
<h2>Dış hizmetler</h2>
${P.ucuncu?.length ? `${tablo(['Hizmet', 'Ne zaman', 'Gönderilen', 'Konum'], P.ucuncu)}
<p>Bu hizmetlere kimlik veya iletişim bilginiz gönderilmez (e-posta bildirimi gibi işlevin kendisi gerektirmedikçe).</p>`
    : `<p>${ad} kişisel veri gönderen bir dış hizmete bağlanmaz.</p>`}
<p>Genel gizlilik ilkelerimiz, bilgi güvenliği tedbirlerimiz ve saklama-imha politikamız ${siteda('Yasal bilgiler')} sayfasında yayımlanır.</p>`,
      },

      {
        id: 'kosullar', baslik: 'Kullanım koşulları', ozet: 'Kullanıcı sözleşmesi',
        html: () => `${ust}
<h2>1. Taraflar ve konu</h2>
<p>Bu koşullar, ${e(S.unvan)} ("${m}") tarafından sunulan ${ad} (${e(P.tanim)}) ile kullanıcı arasındaki ilişkiyi düzenler. ${P.hesap === 'yok' ? 'Uygulamayı kurarak veya kullanarak' : 'Hesap oluşturarak veya Uygulamayı kullanarak'} bu koşulları kabul etmiş olursunuz.${P.ic ? ` Uygulama ${m} çalışanlarına ve ${m}'in yetkilendirdiği kişilere yönelik bir şirket içi araçtır; çalışanlar için iş sözleşmesi ve şirket iç düzenlemeleri de ayrıca geçerlidir.` : ''}</p>
<h2>2. Hesap ve güvenlik</h2>
${liste([
  P.hesap === 'ortak' ? 'Hesaplar yöneticilerce açılır veya onaylanır; erişim, rolünüzün gerektirdiği yetkilerle sınırlıdır.' : P.hesap === 'kisisel' ? 'Kayıt sırasında doğru bilgi vermeyi kabul edersiniz. Hesabınız kayıtla hemen açılır; kurallara aykırı kullanımda hesap kapatılabilir.' : 'Uygulama hesap gerektirmez.',
  'Parolanızı gizli tutmak ve başkalarıyla paylaşmamak sizin sorumluluğunuzdadır. Hesabınızla yapılan işlemler size ait sayılır.',
  'Yetkisiz bir kullanım fark ederseniz derhal parolanızı değiştirin ve yöneticiye bildirin.',
])}
<h2>3. Kabul edilebilir kullanım</h2>
${liste([
  'Uygulamayı yalnız hukuka uygun amaçlarla ve amacına uygun biçimde kullanabilirsiniz.',
  'Yetkiniz olmayan verilere veya sistemlere erişmeye çalışmak, güvenlik önlemlerini aşmak, sistemi aşırı yüklemek veya otomatik araçlarla izinsiz veri toplamak yasaktır.',
  'Başkalarının kişisel verilerini, yalnız işin gerektirdiği ölçüde ve KVKK\'ya uygun olarak girebilirsiniz; gereksiz veya özel nitelikli veri girmemelisiniz.',
  'Yüklediğiniz dosya ve içeriklerin hukuka uygun olduğundan ve gerekli haklara sahip olduğunuzdan siz sorumlusunuz; zararlı yazılım içeren dosya yüklenemez.',
])}
<h2>4. Hizmetin kapsamı ve değişiklikler</h2>
<p>${m}, Uygulamanın özelliklerini geliştirebilir, değiştirebilir, bakım için geçici olarak durdurabilir veya sona erdirebilir. Kesintisiz ve hatasız çalışma garanti edilmez; mümkün olan durumlarda önemli değişiklikler önceden duyurulur.</p>
<h2>5. Sorumluluk</h2>
<p>Uygulamanın sunduğu hesaplama, tanıma ve öneriler yardımcı niteliktedir; ${P.ic ? 'ticari, mali ve resmî kararlar ile beyanlarda kayıtların doğruluğu ilgili birimlerce kontrol edilmelidir' : 'sonuçları kendi kontrolünüzle kullanmalısınız'}. Uygulama "olduğu gibi" sunulur; ${m}, kanunun izin verdiği ölçüde dolaylı zararlar, kâr ve veri kaybından sorumlu tutulamaz. Önemli verilerinizin ayrıca yedeğini almanız önerilir. Kast ve ağır ihmal hâlleri ile kanunen sınırlanamayan sorumluluklar saklıdır.</p>
<h2>6. Fikri mülkiyet</h2>
<p>Uygulamanın yazılımı, arayüzü, metinleri ve markası ${m}'e aittir. Girdiğiniz verilerin hakları size veya ilgili hak sahibine aittir; ${m} bunları yalnız hizmeti sunmak için işler. Ayrıntı: <b>Lisanslar</b>.</p>
<h2>7. Hesabın kapatılması</h2>
<p>${P.hesap === 'kisisel' ? (P.masaustu ? 'Hesabınızı dilediğiniz zaman Ayarlar → Hesap bölümünden kapatabilirsiniz.' : 'Hesabınızı dilediğiniz zaman Hesabım sayfasından kapatabilirsiniz.') : P.hesap === 'ortak' ? 'İş ilişkisi sona erdiğinde veya erişim ihtiyacı kalmadığında hesap yöneticilerce kapatılır.' : ''} Bu koşulların ihlali hâlinde ${m} hesabı askıya alabilir veya kapatabilir. Kapatma sonrası verilerin akıbeti <b>Gizlilik ve çerezler</b> bölümünde açıklanmıştır.</p>
<h2>8. Uygulanacak hukuk</h2>
<p>Bu koşullar Türkiye Cumhuriyeti kanunlarına tabidir. Uyuşmazlıklarda ${m}'in merkezinin bulunduğu yer mahkemeleri ve icra daireleri yetkilidir; tüketici sıfatıyla hareket eden kullanıcıların 6502 sayılı Kanun'dan doğan hakları saklıdır.</p>
<h2>9. Değişiklik</h2>
<p>${m} bu koşulları güncelleyebilir; güncel sürüm bu sayfada yayımlanır. Önemli değişikliklerden sonra kullanıma devam etmeniz, yeni sürümü kabul ettiğiniz anlamına gelir; hesaplı uygulamalarda yeniden onay istenebilir.</p>`,
      },
      {
        id: 'lisans', baslik: 'Lisanslar', ozet: 'Telif, marka ve açık kaynak',
        html: () => `${ust}
<h2>Telif ve marka</h2>
${P.lisans
  ? `<p>${ad} uygulamasının kaynak kodu <b>${e(P.lisans)}</b> lisansıyla dağıtılır; bu lisansın size tanıdığı kullanma, inceleme, değiştirme ve dağıtma hakları saklıdır ve bu metindeki hiçbir hüküm o hakları kısıtlamaz. Lisans metni kurulum klasöründeki LICENSE dosyasındadır. "${m}" ve "${ad}" adları ile logoları ${e(S.unvan)}'ne aittir; lisans bunların marka olarak kullanılmasına izin vermez, değiştirilmiş sürümler başka bir adla dağıtılmalıdır.</p>`
  : `<p>${ad} dahil ${m} uygulamalarının kaynak kodu, arayüz tasarımı, simgeleri, metinleri ve "${m}" adı ile logosu ${e(S.unvan)}'ne aittir ve 5846 sayılı Fikir ve Sanat Eserleri Kanunu ile 6769 sayılı Sınai Mülkiyet Kanunu kapsamında korunur. Yazılı izin olmaksızın kopyalanamaz, çoğaltılamaz, tersine mühendislik yapılamaz veya ticari amaçla kullanılamaz.</p>`}
${P.marka ? `<p>${e(P.marka)}</p>` : ''}
<h2>Açık kaynak bileşenler</h2>
<p>Uygulamalarımız aşağıdaki açık kaynak bileşenlerden yararlanabilir; her biri kendi lisansına tabidir:</p>
${tablo(['Bileşen', 'Lisans'], P.lisanslar || [['.NET ve ASP.NET Core (Microsoft)', 'MIT'], ['Npgsql', 'PostgreSQL Lisansı'], ['PostgreSQL', 'PostgreSQL Lisansı']])}
<p>Lisans metinleri ilgili projelerin resmî kaynaklarında yer alır${P.lisansNotu ? '; ' + e(P.lisansNotu) : ''}.</p>
<h2>İhlal bildirimi</h2>
<p>Haklarınızın ihlal edildiğini düşünüyorsanız ${basvuruCumlesi(P)} bildirimde bulunabilirsiniz.</p>`,
      },

    ];
  }

  // ------------------------------------------------------------------ uygulamayı seç ve çiz
  const profil = PROFILLER.alachemin;
  const bolumler = bolumlerOlustur(profil);
  // Eski bağlantılar (#veri, #cerez, #fikri …) yeni bölümlere yönlenir.
  const ESKI = { veri: 'gizlilik', cerez: 'gizlilik', ucuncu: 'gizlilik', fikri: 'lisans' };

  /** Sekmeli görünüm: sekmeKap ve metinKap içine çizer. Döner: göster(id). */
  function ciz(sekmeKap, metinKap, ilk) {
    const dugmeler = new Map();
    function goster(id) {
      const b = bolumler.find(x => x.id === (ESKI[id] || id)) || bolumler[0];
      for (const [k, d] of dugmeler) { d.setAttribute('aria-selected', String(k === b.id)); d.tabIndex = k === b.id ? 0 : -1; }
      metinKap.innerHTML = `<h1>${e(b.baslik)}</h1>` + b.html();
      metinKap.scrollTop = 0;
      return b.id;
    }
    sekmeKap.replaceChildren();
    for (const b of bolumler) {
      const d = document.createElement('button'); d.type = 'button'; d.setAttribute('role', 'tab');
      const s = document.createElement('b'); s.textContent = b.baslik; const k = document.createElement('small'); k.textContent = b.ozet;
      d.append(s, k); d.addEventListener('click', () => { goster(b.id); sekmeKap.dispatchEvent(new CustomEvent('ay-sekme', { detail: b.id })); });
      dugmeler.set(b.id, d); sekmeKap.append(d);
    }
    goster(ilk);
    return goster;
  }

  window.ALACHEM_YASAL = { surum: SURUM, sirket: SIRKET, profil, bolumler, ciz };
})();
