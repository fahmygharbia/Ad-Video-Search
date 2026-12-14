import { Injectable, computed, signal } from '@angular/core';

export type Lang = 'en' | 'ar' | 'es';

export interface Copy {
  readonly [key: string]: string;
}

/**
 * The three languages the product speaks, with the direction each one lays out in. Arabic is not
 * translated English in a left-to-right box: the whole page mirrors, so `dir` travels with the
 * language and every style uses logical properties.
 */
export const LANGUAGES: ReadonlyArray<{ id: Lang; label: string; dir: 'ltr' | 'rtl' }> = [
  { id: 'en', label: 'English', dir: 'ltr' },
  { id: 'ar', label: 'العربية', dir: 'rtl' },
  { id: 'es', label: 'Español', dir: 'ltr' },
];

const EN: Copy = {
  brand: 'Ad Video Search',
  'nav.signIn': 'Sign in',
  'nav.create': 'Create an account',
  'nav.theme.system': 'System',
  'nav.theme.light': 'Light',
  'nav.theme.dark': 'Dark',
  'nav.language': 'Language',
  'hero.eyebrow': 'Ad research for media buyers',
  'hero.title': 'Every competitor video ad, from three libraries, in one search.',
  'hero.lede':
    "Meta Ad Library, Google's Transparency Center and TikTok's Creative Center answer the same keyword at once. Every card says what its source does not provide, so a gap never reads as an empty result, and every video you can have is one click from your editor.",
  'hero.note': "The platforms' own public libraries. No login to a source, no proxy pool, no scraping behind a wall.",
  'sources.title': 'One search, three honest answers',
  'sources.lede': 'The three libraries are not the same shape, and the product does not pretend they are.',
  'meta.gives': 'Video and image ads with run dates, advertiser and a file you can take.',
  'meta.limit':
    'One page per query, 24 to 30 ads. Meta refuses page two, so a wider result comes from another keyword or country.',
  'google.gives': 'Run dates on every record, advertiser and destination domain, forty ads a page.',
  'google.limit':
    'No downloadable video: Google plays a preview and serves no file. Those cards say so instead of offering a download that cannot work.',
  'tiktok.gives': 'A 720p file on every video, with its cover image and duration.',
  'tiktok.limit':
    'No run dates, and the brand name is often empty. The card says "Unknown advertiser" rather than showing a blank.',
  'how.title': 'How it works',
  'how.step1.title': 'Search a keyword in a country',
  'how.step1.body': 'One keyword, one country, one date window. Each source answers for itself, with its count and its time.',
  'how.step2.title': 'Compare what came back',
  'how.step2.body': 'Filter by platform, media type, advertiser, duration or destination, and see exactly how many cards each source actually gave you.',
  'how.step3.title': 'Take the files',
  'how.step3.body': 'Download one video, or send a selection of three or more to a batch and get one archive with a manifest your editor can open.',
  'limits.title': 'What this tool does not do',
  'limits.1': 'It cannot fetch page two from Meta. One page is what the library gives, and the screen says "one page only" beside the platform\'s own total.',
  'limits.2': 'It cannot download a Google video. Google serves a preview, not a file, so those cards are marked and left out of selection.',
  'limits.3': 'It cannot date a TikTok ad. The Creative Center publishes no run dates, so those cards sort last and say so.',
  'limits.4': 'Filters narrow what was fetched. They never widen it: a wider result is another search, and the count line tells you which is which.',
  'limits.5': 'It keeps no ad library of its own. A search is held for minutes, not months, and nothing about your searches is sold or shared.',
  'plans.title': 'Plans',
  'plans.lede':
    'Pricing is not published yet. The page has the room for it; the numbers and what each plan includes will appear here before the product goes on sale.',
  'plans.price': 'Price to be set',
  'plans.starter': 'Starter',
  'plans.starter.note': 'For one buyer testing a market.',
  'plans.studio': 'Studio',
  'plans.studio.note': 'For a team that ships ads every week.',
  'plans.team': 'Team',
  'plans.team.note': 'For an agency running several brands.',
  'cta.title': 'Start with one keyword',
  'cta.body': 'Create an account and search the three libraries for the first time in a minute.',
};

const AR: Copy = {
  brand: 'بحث الفيديو الإعلاني',
  'nav.signIn': 'تسجيل الدخول',
  'nav.create': 'إنشاء حساب',
  'nav.theme.system': 'النظام',
  'nav.theme.light': 'فاتح',
  'nav.theme.dark': 'داكن',
  'nav.language': 'اللغة',
  'hero.eyebrow': 'بحث إعلاني لمسؤولي الوسائط',
  'hero.title': 'كل إعلان فيديو لمنافسيك، من ثلاث مكتبات، في بحث واحد.',
  'hero.lede':
    'مكتبة إعلانات ميتا ومركز الشفافية في جوجل ومركز إبداعات تيك توك تجيب عن الكلمة نفسها في وقت واحد. كل بطاقة تقول ما لا تقدمه مكتبتها، فلا يُقرأ النقص كنتيجة فارغة، وكل فيديو متاح لك على بعد نقرة من محرّرك.',
  'hero.note': 'المكتبات العامة للمنصات نفسها. بلا تسجيل دخول إلى مصدر، وبلا وكلاء وسيط، وبلا تجريف خلف جدار.',
  'sources.title': 'بحث واحد، ثلاث إجابات صادقة',
  'sources.lede': 'المكتبات الثلاث ليست بالشكل نفسه، والمنتج لا يدّعي أنها كذلك.',
  'meta.gives': 'إعلانات فيديو وصور مع تواريخ النشر والمعلن وملف يمكنك أخذه.',
  'meta.limit': 'صفحة واحدة لكل بحث، من 24 إلى 30 إعلاناً. ميتا ترفض الصفحة الثانية، فالنتيجة الأوسع تأتي من كلمة أو بلد آخر.',
  'google.gives': 'تواريخ النشر على كل سجل، والمعلن والنطاق المقصود، وأربعون إعلاناً في الصفحة.',
  'google.limit': 'لا فيديو قابل للتنزيل: جوجل تعرض معاينة ولا تقدم ملفاً. تلك البطاقات تقول ذلك بدل أن تعرض تنزيلاً لا يعمل.',
  'tiktok.gives': 'ملف بدقة 720p لكل فيديو، مع صورة الغلاف والمدة.',
  'tiktok.limit': 'لا تواريخ نشر، واسم العلامة غالباً فارغ. البطاقة تكتب "معلن غير معروف" بدل أن تترك فراغاً.',
  'how.title': 'كيف يعمل',
  'how.step1.title': 'ابحث بكلمة في بلد',
  'how.step1.body': 'كلمة واحدة، وبلد واحد، ونطاق زمني واحد. كل مصدر يجيب عن نفسه، بعدده وزمنه.',
  'how.step2.title': 'قارن ما وصل',
  'how.step2.body': 'رشّح حسب المنصة أو نوع الوسائط أو المعلن أو المدة أو النطاق، واعرف كم بطاقة أعطاك كل مصدر فعلاً.',
  'how.step3.title': 'خُذ الملفات',
  'how.step3.body': 'نزّل فيديو واحداً، أو أرسل ثلاثة أو أكثر إلى دفعة واحدة واحصل على أرشيف واحد مع بيان يفتحه محرّرك.',
  'limits.title': 'ما لا يفعله هذا المنتج',
  'limits.1': 'لا يجلب الصفحة الثانية من ميتا. صفحة واحدة هي ما تعطيه المكتبة، والشاشة تكتب "صفحة واحدة فقط" بجانب العدد الذي تعلنه المنصة.',
  'limits.2': 'لا ينزّل فيديو من جوجل. جوجل تقدم معاينة لا ملفاً، فتلك البطاقات معلّمة ومستبعدة من الاختيار.',
  'limits.3': 'لا يؤرّخ إعلان تيك توك. مركز الإبداعات لا ينشر تواريخ، فتلك البطاقات تُرتَّب أخيراً وتقول ذلك.',
  'limits.4': 'المرشّحات تضيّق ما تم جلبه، ولا توسّعه أبداً: النتيجة الأوسع بحث آخر، وسطر العدد يوضّح الفرق.',
  'limits.5': 'لا يحتفظ بمكتبة إعلانات خاصة به. البحث يبقى دقائق لا أشهر، ولا شيء عن بحثك يُباع أو يُشارك.',
  'plans.title': 'الخطط',
  'plans.lede': 'الأسعار لم تُنشر بعد. الصفحة فيها مكانها، والأرقام وما تشمله كل خطة ستظهر هنا قبل بيع المنتج.',
  'plans.price': 'السعر يُحدَّد لاحقاً',
  'plans.starter': 'البداية',
  'plans.starter.note': 'لمشترٍ واحد يختبر سوقاً.',
  'plans.studio': 'الاستوديو',
  'plans.studio.note': 'لفريق ينشر إعلانات كل أسبوع.',
  'plans.team': 'الفريق',
  'plans.team.note': 'لوكالة تدير عدة علامات.',
  'cta.title': 'ابدأ بكلمة واحدة',
  'cta.body': 'أنشئ حساباً وابحث في المكتبات الثلاث لأول مرة في دقيقة.',
};

const ES: Copy = {
  brand: 'Búsqueda de Vídeo Publicitario',
  'nav.signIn': 'Iniciar sesión',
  'nav.create': 'Crear una cuenta',
  'nav.theme.system': 'Sistema',
  'nav.theme.light': 'Claro',
  'nav.theme.dark': 'Oscuro',
  'nav.language': 'Idioma',
  'hero.eyebrow': 'Investigación publicitaria para compradores de medios',
  'hero.title': 'Todos los vídeos de tus competidores, de tres bibliotecas, en una búsqueda.',
  'hero.lede':
    'La biblioteca de anuncios de Meta, el Centro de Transparencia de Google y el Centro Creativo de TikTok responden a la misma palabra a la vez. Cada tarjeta dice qué no ofrece su fuente, así un hueco nunca se lee como un resultado vacío, y cada vídeo disponible está a un clic de tu editor.',
  'hero.note': 'Las bibliotecas públicas de las propias plataformas. Sin iniciar sesión en una fuente, sin grupo de proxies, sin scraping tras un muro.',
  'sources.title': 'Una búsqueda, tres respuestas honestas',
  'sources.lede': 'Las tres bibliotecas no tienen la misma forma, y el producto no finge que sí.',
  'meta.gives': 'Anuncios de vídeo e imagen con fechas de publicación, anunciante y un archivo que puedes llevarte.',
  'meta.limit': 'Una página por búsqueda, de 24 a 30 anuncios. Meta rechaza la segunda página, así que un resultado más amplio viene de otra palabra o país.',
  'google.gives': 'Fechas en cada registro, anunciante y dominio de destino, cuarenta anuncios por página.',
  'google.limit': 'Sin vídeo descargable: Google muestra una vista previa y no sirve archivo. Esas tarjetas lo dicen en vez de ofrecer una descarga que no funcionaría.',
  'tiktok.gives': 'Un archivo 720p en cada vídeo, con su imagen de portada y su duración.',
  'tiktok.limit': 'Sin fechas de publicación, y el nombre de la marca suele estar vacío. La tarjeta dice "Anunciante desconocido" en lugar de dejar un hueco.',
  'how.title': 'Cómo funciona',
  'how.step1.title': 'Busca una palabra en un país',
  'how.step1.body': 'Una palabra, un país, un rango de fechas. Cada fuente responde por sí misma, con su recuento y su tiempo.',
  'how.step2.title': 'Compara lo que llegó',
  'how.step2.body': 'Filtra por plataforma, tipo de medio, anunciante, duración o destino, y ve exactamente cuántas tarjetas te dio cada fuente.',
  'how.step3.title': 'Llévate los archivos',
  'how.step3.body': 'Descarga un vídeo, o envía tres o más a un lote y recibe un solo archivo con un manifiesto que tu editor puede abrir.',
  'limits.title': 'Lo que esta herramienta no hace',
  'limits.1': 'No trae la segunda página de Meta. Una página es lo que da la biblioteca, y la pantalla dice "solo una página" junto al total que declara la plataforma.',
  'limits.2': 'No descarga un vídeo de Google. Google sirve una vista previa, no un archivo, así que esas tarjetas quedan marcadas y fuera de la selección.',
  'limits.3': 'No puede fechar un anuncio de TikTok. El Centro Creativo no publica fechas, así que esas tarjetas van al final y lo dicen.',
  'limits.4': 'Los filtros estrechan lo que se trajo; nunca lo amplían: un resultado más amplio es otra búsqueda, y la línea de recuento lo aclara.',
  'limits.5': 'No guarda una biblioteca de anuncios propia. Una búsqueda se conserva minutos, no meses, y nada de tus búsquedas se vende ni se comparte.',
  'plans.title': 'Planes',
  'plans.lede': 'Los precios aún no están publicados. La página tiene el espacio; las cifras y lo que incluye cada plan aparecerán aquí antes de la venta.',
  'plans.price': 'Precio por definir',
  'plans.starter': 'Inicial',
  'plans.starter.note': 'Para un comprador que prueba un mercado.',
  'plans.studio': 'Estudio',
  'plans.studio.note': 'Para un equipo que publica anuncios cada semana.',
  'plans.team': 'Equipo',
  'plans.team.note': 'Para una agencia con varias marcas.',
  'cta.title': 'Empieza con una palabra',
  'cta.body': 'Crea una cuenta y busca en las tres bibliotecas por primera vez en un minuto.',
};

const DICTIONARIES: Record<Lang, Copy> = { en: EN, ar: AR, es: ES };

/**
 * The page's language, its direction, and the words. The language starts from the browser's own
 * preference, so a Spanish or Arabic visitor lands in their language without choosing one first.
 */
@Injectable({ providedIn: 'root' })
export class Locale {
  private readonly langSignal = signal<Lang>(detect());

  readonly lang = this.langSignal.asReadonly();

  readonly dir = computed(() => LANGUAGES.find((language) => language.id === this.langSignal())?.dir ?? 'ltr');

  readonly languages = LANGUAGES;

  set(lang: Lang): void {
    this.langSignal.set(lang);
    document.documentElement.lang = lang;
    document.documentElement.dir = this.dir();
    try {
      localStorage.setItem('advideosearch.lang', lang);
    } catch {
      // A private window that refuses storage still gets the language for this visit.
    }
  }

  /** One key, in the current language, falling back to English rather than to a blank. */
  t(key: string): string {
    return DICTIONARIES[this.langSignal()][key] ?? EN[key] ?? key;
  }
}

function detect(): Lang {
  try {
    const stored = localStorage.getItem('advideosearch.lang') as Lang | null;

    if (stored && LANGUAGES.some((language) => language.id === stored)) {
      return stored;
    }
  } catch {
    // No storage: fall through to the browser's own preference.
  }

  const preferred = navigator.language.slice(0, 2).toLowerCase();

  return preferred === 'ar' ? 'ar' : preferred === 'es' ? 'es' : 'en';
}
