using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed class AppRelease
    {
        internal readonly string Version;
        internal readonly string Date;
        internal readonly string Title;
        internal readonly string Summary;
        internal readonly string[] Features;
        internal readonly string[] Fixes;

        internal AppRelease(string version, string date, string title, string summary, string[] features, string[] fixes)
        {
            Version = version;
            Date = date;
            Title = title;
            Summary = summary;
            Features = features;
            Fixes = fixes;
        }
    }

    internal static class AppChangelog
    {
        internal const string CurrentVersion = "0.21.0";
        internal const string CurrentDate = "29.12.2026";
        internal static readonly AppRelease[] Releases = {
            new AppRelease(CurrentVersion, CurrentDate, "Заряд Razer Basilisk V3 Pro",
                "Добавлена экспериментальная поддержка Basilisk V3 Pro через приёмник 2,4 ГГц и USB-кабель. Для чтения заряда закройте Synapse. Проверено на имитации.",
                new[] {
                    "Оверлей и трей показывают процент и состояние зарядки мыши.",
                    "У кабеля приоритет перед приёмником. После отключения обоих интерфейсов Basilisk программа возвращается к Bloody.",
                    "В диагностику мыши добавлены сведения о подключении Basilisk и ответах на запросы заряда."
                }, new string[0]),
            new AppRelease("0.20.18", "16.12.2026", "Улучшена история изменений",
                "Выровнены элементы экрана, исправлены категории записей, диапазон дат и пустые состояния.",
                new string[0], new[] {
                    "Кнопки и метка текущей версии получили аккуратное выравнивание.",
                    "В ленте истории убраны пустые промежутки, а фильтры показывают только подходящие записи.",
                    "Число версий, даты и легенда теперь соответствуют содержимому истории."
                }),
            new AppRelease("0.20.17", "15.12.2026", "Очистка кода настроек и документации",
                "Удалены неиспользуемые перегрузки конструктора окна настроек и исправлены ссылки в README.",
                new string[0], new string[0]),
            new AppRelease("0.20.16", "15.12.2026", "Адаптивные настройки Nocturne",
                "Оверлей, трей, анимации, горячие клавиши и обновления перестраиваются при изменении ширины окна.",
                new[] {
                    "В широком окне карточки располагаются в двух колонках. При сужении окна они идут друг под другом, а меню разделов остаётся слева.",
                    "В разделе «Трей» можно посмотреть оба варианта значков и меню с показаниями двух устройств.",
                    "В разделе «Обновления» статус и описание выпуска видны рядом в широком окне."
                }, new[] {
                    "Вертикальная прокрутка сохраняется, а горизонтальная полоса после сужения окна скрывается."
                }),
            new AppRelease("0.20.15", "15.12.2026", "Библиотека подсветки в узком окне",
                "Быстрые эффекты и профили Chroma остаются видимыми кнопками при изменении размера окна.",
                new[] {
                    "В окне средней ширины библиотека остаётся слева, а кольца, яркость и настройки располагаются друг под другом.",
                    "В самом узком окне библиотека располагается над кольцами внутри вкладки. Меню разделов остаётся слева."
                }, new string[0]),
            new AppRelease("0.20.14", "15.12.2026", "Библиотека подсветки Barracuda",
                "Быстрые эффекты и профили Chroma собраны в одной библиотеке. В профилях можно задавать цвет отдельных сегментов колец.",
                new[] {
                    "В широком окне библиотека, интерактивные кольца и редактор слоёв видны одновременно. В узком окне эффекты и профили доступны из общего списка.",
                    "Выберите сегменты на любой чашке, задайте им общий цвет или погасите их. Выбор зоны зеркально отображается на обеих чашках.",
                    "Из любого быстрого эффекта можно создать редактируемый профиль с текущими настройками."
                }, new[] {
                    "Сохранение профиля сохраняет актуальный статус гарнитуры, в том числе сообщение об управлении подсветкой со стороны Synapse."
                }),
            new AppRelease("0.20.13", "15.12.2026", "Быстрое открытие списка «Бездействие»",
                "Список таймера автоотключения колец открывается без прежней задержки.",
                new string[0], new[] {
                    "Устранён повторный расчёт разметки при открытии длинных списков в настройках."
                }),
            new AppRelease("0.20.12", "15.12.2026", "Подсветка Barracuda без Chroma",
                "Режим «Оверлей» отправляет цвета напрямую на USB-приёмник Barracuda X Chroma.",
                new[] {
                    "Прямое управление шестью зонами подсветки Barracuda X Chroma при закрытом ПО Razer."
                }, new string[0]),
            new AppRelease("0.20.11", "14.12.2026", "Оформление зарядки в трее",
                "В разделе «Трей» доступны старое оформление и две новые анимации зарядки.",
                new[] {
                    "«Старый дизайн» сохраняет прежний вид значков и выбран по умолчанию.",
                    "«Windows 11» показывает движущуюся подсветку, а «Аккумулятор» — уровень заполнения и блик во время зарядки.",
                    "В общем режиме цвет показывает, какое устройство заряжается. Проценты обоих устройств видны в меню.",
                    "Приложение сохраняет выбранное оформление и учитывает настройку эффектов анимации Windows."
                }, new string[0]),
            new AppRelease("0.20.10", "14.12.2026", "Закрепление окна и прозрачность оверлея",
                "Окно настроек и панель заряда можно закреплять поверх других окон независимо. Прозрачность панели регулируется под предпросмотром.",
                new[] {
                    "Настройки открываются обычным окном. Канцелярская кнопка слева от «Свернуть» закрепляет его до закрытия.",
                    "На вкладке «Оверлей» можно закрепить панель заряда поверх окон и выбрать её прозрачность от 0% до 70%. Нажмите «Сохранить», чтобы применить изменения.",
                    "При перемещении панель временно поднимается поверх окон. После завершения восстанавливается выбранный режим и клики снова проходят сквозь панель."
                }, new string[0]),
            new AppRelease("0.20.9", "14.12.2026", "Горячая клавиша микрофона Barracuda",
                "Микрофон Barracuda можно включать и выключать в Windows по сочетанию клавиш, даже когда активно другое приложение.",
                new[] {
                    "Назначьте сочетание в разделе «Горячие клавиши», в строке «Включить / выключить микрофон». По умолчанию поле пустое.",
                    "Физическая кнопка гарнитуры действует отдельно. Сочетание снова работает после подключения USB-приёмника."
                }, new string[0]),
            new AppRelease("0.20.8", "14.12.2026", "Уведомления о новых версиях",
                "Когда доступно обновление, Nocturne показывает карточку, а на значках в трее появляется метка. Кнопка «Что нового» открывает вкладку «Обновления».",
                new[] {
                    "Метка и пункт меню обновления доступны в общем и раздельном режимах трея.",
                    "Кнопка «Позже» откладывает напоминание на 24 часа, в том числе после перезапуска."
                }, new string[0]),
            new AppRelease("0.20.7", "13.12.2026", "Анимация зарядки и настройки при 125%",
                "Белая волна проходит через значки наушников и мыши целиком, а их контуры плавно светятся. При масштабе Windows 125% вкладка «Обновления» помещается в сжатом окне.",
                new[] {
                    "Анимация зарядки. Белая волна проходит через значки, а контуры устройств плавно светятся."
                }, new[] {
                    "При масштабе Windows 125% окно настроек и вкладка «Обновления» помещаются по ширине.",
                    "Минимальный размер окна настроек учитывает масштаб Windows."
                }),
            new AppRelease("0.20.6", "13.12.2026", "Анимация зарядки устройств",
                "Во время зарядки наушники и мышь мягко меняют яркость, а по их контуру проходит поток энергии. Молнии получили более свободное положение.",
                new[] {
                    "Дыхание и поток энергии объединены в спокойный цикл длительностью 2,4 секунды для каждого устройства.",
                    "Процент и размер оверлея остаются неподвижными; анимация останавливается при скрытии панели и работе от батареи.",
                    "Молнии наушников и мыши сдвинуты на 3 px вправо, чтобы не прилегать к значкам устройств."
                }, new string[0]),
            new AppRelease("0.20.5", "13.12.2026", "Адаптивные настройки и надёжные кнопки",
                "Настройки учитывают увеличенный текст, подсветка растягивается вместе с окном, а кнопки разворачивания и восстановления срабатывают с первого клика.",
                new[] {
                    "Карточки оверлея подстраиваются под масштаб и размер текста; при нехватке места появляется вертикальная прокрутка.",
                    "Вкладка «Подсветка» и редактор профилей растягиваются по ширине окна."
                }, new[] {
                    "Кнопки разворачивания и восстановления больше не срабатывают дважды за один клик."
                }),
            new AppRelease("0.20.4", "13.12.2026", "Меньше нагрузки на процессор",
                "Оверлей тратит меньше времени процессора на проверку Synapse, в том числе при активной RGB-подсветке.",
                new string[0], new[] {
                    "Для проверки Synapse используется один снимок списка процессов.",
                    "При запуске Synapse оверлей передаёт ему подсветку и продолжает читать заряд пассивно. После закрытия Synapse возвращается выбранный эффект."
                }),
            new AppRelease("0.20.3", "13.12.2026", "Обновление сразу до последней версии",
                "Приложение проверяет свежий стабильный выпуск и обновляется до него за один шаг, даже если пропущено несколько версий.",
                new[] {
                    "Переход напрямую на последний стабильный выпуск, даже если промежуточные версии пропущены."
                }, new[] {
                    "Проверка обновлений обходит кэш адреса последнего выпуска на GitHub.",
                    "Перед скачиванием приложение проверяет версию ещё раз. Если она изменилась, вкладка предлагает подтвердить новый выпуск."
                }),
            new AppRelease("0.20.2", "13.12.2026", "Плавнее изменение размеров настроек",
                "Окно настроек перерисовывается целиком при растягивании, а описание обновления сохраняет прокрутку.",
                new string[0], new[] {
                    "При перетягивании рамки пересчитывается только открытая вкладка.",
                    "Высота блока с описанием обновления меняется одним шагом при переразметке текста."
                }),
            new AppRelease("0.20.1", "13.12.2026", "Тёмная рамка окна настроек",
                "Рамка окна настроек сохраняет тёмный цвет при переключении на другое окно.",
                new string[0], new[] { "Убрана белая рамка при потере фокуса." }),
            new AppRelease("0.20.0", "13.12.2026", "Изменяемый размер окна настроек",
                "Окно настроек можно свернуть в панель задач, развернуть до рабочей области экрана и растянуть за любую сторону или угол.",
                new[] {
                    "Минимальный размер окна настроек — 704 × 682 при масштабе Windows 100%.",
                    "Двойной клик по заголовку разворачивает окно и возвращает прежние размеры.",
                    "После сворачивания сохраняются открытая вкладка и несохранённые изменения."
                }, new string[0]),
            new AppRelease("0.19.6", "13.12.2026", "Чёткий текст и списки Nocturne",
                "Текст стал чётче благодаря субпиксельному сглаживанию. Выпадающие поля полностью рисуются приложением и не оставляют системных рамок после закрытия.",
                new string[0], new[] {
                    "ClearTypeGridFit улучшил чёткость текста в настройках, истории, эквалайзере, подсветке и окне звука.",
                    "Собственные выпадающие поля не оставляют системных рамок и пунктира после закрытия меню.",
                    "Повторный клик по полю и клик вне списка закрывают меню с первого раза."
                }),
            new AppRelease("0.19.5", "13.12.2026", "Исправление выключения подсветки",
                "В режиме «Оверлей» выключение подсветки подтверждает яркость 0% и отправляет чёрный кадр обеим чашкам.",
                new string[0], new[] {
                    "При выключении оверлей сохраняет управление цветом.",
                    "Строка состояния показывает отправку эффекта и подтверждённую яркость."
                }),
            new AppRelease("0.19.4", "13.12.2026", "Автозагрузка и сохранение настроек",
                "Оверлей можно запускать при входе в Windows. После обновления сохраняются автозагрузка, настройки оверлея, профили Chroma и пресеты эквалайзера.",
                new[] {
                    "Добавьте оверлей в автозагрузку через «Настройки → Оверлей».",
                    "После перезапуска восстанавливаются видимость оверлея, показ времени Razer и громкость прослушивания при проверке микрофона.",
                    "Возврат из быстрых эффектов к профилям Chroma восстанавливает последний выбранный профиль."
                }, new[] { "Ошибка записи пресета эквалайзера сохраняет предыдущий список и активный выбор." }),
            new AppRelease("0.19.3", "13.12.2026", "Режимы подсветки и рамки списков",
                "Быстрые эффекты и профили Chroma собраны в переключатель режимов. У раздела «Подсветка» появился значок «БЕТА». Исправлены обрезанные рамки списков и перекрытие поля названия профиля.",
                new[] { "Переключатель «Режим подсветки» и значок «БЕТА» рядом с разделом." },
                new[] { "Скруглённые поля, отдельная строка названия профиля и отступы рядом со списками." }),
            new AppRelease("0.19.2", "13.12.2026", "Исправление выпадающих списков",
                "Исправлены двойные системные меню, смещение выпадающих списков и системная рамка названия профиля Chroma.",
                new string[0], new[] {
                    "Физический клик открывает только меню Nocturne, выровненное по своему полю.",
                    "Повторный клик закрывает список; название профиля получило единое тёмное оформление."
                }),
            new AppRelease("0.19.1", "13.12.2026", "Профили Chroma и списки настроек",
                "Переработан редактор профилей подсветки, а все выпадающие списки настроек получили единое оформление Nocturne.",
                new[] {
                    "Полные строки слоёв показывают эффект, зоны и приоритет, а выбранный слой открывается в отдельном редакторе.",
                    "Скруглённые выпадающие списки с галочкой выбора, прокруткой и управлением с клавиатуры."
                }, new[] {
                    "Цвета и параметры слоя разнесены по строкам, действия с профилем и порядком слоёв стали понятнее."
                }),
            new AppRelease("0.19.0", "13.12.2026", "Подсветка Barracuda X Chroma",
                "Новая вкладка «Подсветка» управляет яркостью, цветом и эффектами Barracuda X Chroma через USB-приёмник.",
                new[] {
                    "Включение и яркость колец, предпросмотр шести зон и восемь быстрых эффектов.",
                    "Локальные профили со слоями, аудиометр, цвет экрана и автоматическое гашение колец.",
                    "Оверлей уступает управление Synapse и восстанавливает локальный эффект после его закрытия."
                }, new string[0]),
            new AppRelease("0.18.4", "13.12.2026", "Отключённый микрофон в оверлее",
                "Оверлей показывает перечёркнутый микрофон, когда микрофон отключён кнопкой на гарнитуре Razer.",
                new[] { "Значок появляется в углу иконки наушников и исчезает при включении микрофона или потере статуса." },
                new string[0]),
            new AppRelease("0.18.3", "12.12.2026", "Прокрутка и отступы настроек",
                "Исправлены полосы прокрутки и симметрия отступов во вкладке «Анимации».",
                new string[0], new[] {
                    "Вертикальная полоса прокрутки стала тёмной, горизонтальная полоса убрана.",
                    "Восстановлены поля содержимого по 25 px, карточки и подсказка помещаются без уменьшения шрифта."
                }),
            new AppRelease("0.18.2", "12.12.2026", "Читаемость и новый экран обновления",
                "Улучшена читаемость текста во всех настройках и переработан экран обновления.",
                new[] { "Новый экран обновления показывает переход версий, прогресс и изменения без лишней прокрутки." },
                new[] { "Основной текст стал крупнее и плотнее, двойная отрисовка подписей устранена." }),
            new AppRelease("0.18.1", "12.12.2026", "Шрифты в настройках",
                "Исправлено отображение тонкого и пиксельного текста во всех разделах настроек и истории изменений.",
                new string[0], new[] {
                    "Все подписи настроек, вкладка «Обновления» и история используют Segoe UI с единым сглаживанием.",
                    "Номер версии и мелкие служебные подписи стали крупнее и читаемее."
                }),
            new AppRelease("0.18.0", "12.12.2026", "Обновления и значок приложения",
                "Проверка новых версий в настройках, установка с перезапуском и новый значок EXE.",
                new[] { "Подписанные выпуски GitHub, фоновая проверка и возврат к прежней сборке при сбое запуска.",
                    "Значок приложения с синими и зелёной секциями заряда." }, new string[0]),
            new AppRelease("0.17.2", "12.12.2026", "Состояние микрофона",
                "Нейтральное оформление состояний микрофона и подсказка к прочерку.",
                new[] { "При наведении на физическое состояние видно, ждём ли мы события от кнопки или потеряна связь." },
                new[] { "Физическое состояние обновляется сразу после HID-события, а программный переключатель использует нейтральные цвета." }),
            new AppRelease("0.17.1", "12.12.2026", "Текст и значки в окне звука",
                "Окно звука использует единое сглаживание текста и показывает значки приложений.",
                new[] { "Значок микшера у заголовка и отдельные значки приложений на выходе Barracuda." },
                new[] { "Убрано наложение надписей и ползунков при фокусе на переключателе Windows." }),
            new AppRelease("0.17.0", "12.12.2026", "Микрофон и громкость Barracuda",
                "Окно звука в трее с вкладками «Микрофон» и «Громкость».",
                new[] {
                    "Состояние физической кнопки в карточке Razer и отдельное отключение микрофона в Windows.",
                    "Уровни микрофона, наушников и активных приложений на физическом выходе Barracuda.",
                    "Проверка микрофона со шкалой входного сигнала и временным прослушиванием своего голоса."
                }, new string[0]),
            new AppRelease("0.16.0", "12.12.2026", "Версия и история изменений",
                "В настройках появился номер версии и подробная история развития приложения.",
                new[] {
                    "Версия и подсказка. Номер текущей версии всегда доступен внизу боковой панели.",
                    "История изменений. Детали каждой версии или общая лента с фильтрами новых функций и исправлений."
                }, new string[0]),
            new AppRelease("0.15.0", "12.12.2026", "Стабильные показания и сохранение",
                "Финальный этап: спокойные проценты Bloody и понятная обратная связь при сохранении настроек.",
                new[] {
                    "Сглаживание заряда Bloody. Медиана пяти свежих отчётов и подтверждение изменения в течение 20 секунд.",
                    "Статус сохранения. Подсветка несохранённых правок и зелёное подтверждение на три секунды."
                },
                new[] {
                    "Убраны скачки процента Bloody 503E между соседними значениями.",
                    "Оверлей, меню и числовой значок мыши теперь получают одно согласованное показание."
                }),
            new AppRelease("0.14.0", "12.12.2026", "Автоотключение Razer",
                "Управление таймером простоя гарнитуры появилось прямо в меню оверлея.",
                new[] {
                    "Таймер автоотключения. Выкл., 5, 15, 30, 45 или 60 минут простоя на батарее.",
                    "Текущее значение читается с гарнитуры и отмечается галочкой после подтверждения."
                },
                new[] { "Команды таймера блокируются при потере связи или активном Synapse, чтобы не отправить запись вслепую." }),
            new AppRelease("0.13.0", "12.12.2026", "Режим трея и подсказки",
                "Настройки стали компактнее, а режим значков трея — переключаемым и восстанавливаемым.",
                new[] {
                    "Два режима трея. Один общий значок или отдельные числовые значки обоих устройств.",
                    "Информационные плашки. Единые голубые подсказки в разделах настроек."
                },
                new[] {
                    "Исправлены чёрные углы карточек трея при повторной отрисовке.",
                    "Длинные статусы больше не растягивают меню и не нарушают симметрию полей."
                }),
            new AppRelease("0.12.0", "12.12.2026", "Свои пресеты и закрытие Synapse",
                "Эквалайзер получил локальные пресеты, просмотр эталонных кривых и удобную разблокировку записи.",
                new[] {
                    "Два пользовательских пресета. Создание, копирование, редактирование и удаление с сохранением в INI.",
                    "Просмотр встроенных кривых. Game, Music, Movie и «Музыка Syn» открываются без USB-записи.",
                    "Закрытие Synapse из меню. Штатный выход Razer прямо из блокированного действия."
                },
                new[] { "После закрытия Synapse меню остаётся открытым, показывает результат и повторно читает активный пресет." }),
            new AppRelease("0.11.0", "12.12.2026", "Настройки Nocturne",
                "Стандартная таблица заменена безрамочным окном с разделами и живым предпросмотром.",
                new[] {
                    "Новое окно настроек. Оверлей, анимации и горячие клавиши в единой тёмной теме.",
                    "Предпросмотр эффектов. Компактная панель использует тот же рендерер, что и рабочий оверлей."
                },
                new[] { "Исправлены обрезание длинных названий, повторная отрисовка списков и горизонтальная прокрутка анимаций." }),
            new AppRelease("0.10.0", "11.12.2026", "Меню и редактор Nocturne",
                "Интерфейс трея и десятиполосный редактор переведены на общий визуальный язык Nocturne.",
                new[] {
                    "Тёмное меню трея. Карточки устройств, полосы заряда, иконки и чекбоксы.",
                    "Обновлённый редактор EQ. Зелёные ползунки, нулевые отметки и управление с клавиатуры и мыши."
                },
                new[] { "Двойной клик обнуляет только выбранную полосу, а «Сбросить» не применяет кривую без команды пользователя." }),
            new AppRelease("0.9.0", "10.12.2026", "Эквалайзер Razer без Synapse",
                "Оверлей научился читать и переключать пресеты гарнитуры через USB-приёмник.",
                new[] {
                    "Пресеты Game, Music и Movie. Переключение из меню с галочкой активного варианта.",
                    "Пользовательская кривая. Десять полос от 31 Гц до 16 кГц и отдельная кнопка «Применить».",
                    "«Музыка Syn». Дополнительная кривая по эталонному снимку Synapse."
                },
                new[] { "Перед записью кривой выбирается аппаратный Custom, а результат сверяется повторным чтением всех десяти значений." }),
            new AppRelease("0.8.0", "10.12.2026", "Прогноз времени работы",
                "По фактической скорости разряда Razer оверлей рассчитывает оставшееся время работы.",
                new[] {
                    "Режим «Заряд / время». Переключение по Ctrl+F2 или из меню трея.",
                    "История разряда. До 20 интервалов за 30 дней с восстановлением после перезапуска.",
                    "Подпись «Замер» до накопления пяти процентных пунктов и прогноз в часах или минутах после."
                },
                new[] { "Зарядка, отключение, сон ПК и скачки процента прерывают замер, чтобы не искажать прогноз." }),
            new AppRelease("0.7.0", "10.12.2026", "Анимации связи Razer",
                "Разрыв и восстановление соединения стали заметны без посторонних окон и уведомлений.",
                new[] {
                    "Потеря связи. «Двойной импульс» и «Сбой сигнал» с постоянным красным значком после эффекта.",
                    "Восстановление связи. «Бегущий контур» и «Зелёная волна» с возвратом процента."
                },
                new[] { "Повторные отчёты не перезапускают эффект, а новый разрыв сразу отменяет зелёную анимацию." }),
            new AppRelease("0.6.0", "09.12.2026", "Последний подтверждённый заряд",
                "Временная тишина приёмника или запуск вместе с фирменным ПО больше не стирают полезное показание.",
                new[] {
                    "Восстановление последнего заряда. Для Razer и Bloody 503E с пометкой «Последний заряд».",
                    "Повторное чтение Bloody. Новая попытка после 22 секунд без отчётов."
                },
                new[] {
                    "При работающем Synapse коллекция Razer открывается только на чтение.",
                    "Для нового или отключённого приёмника вместо устаревшего числа показывается прочерк."
                }),
            new AppRelease("0.5.0", "09.12.2026", "Поддержка Bloody 5F45",
                "К 503E добавился второй приёмник Bloody с автономным и пассивным режимами чтения.",
                new[] {
                    "Bloody 09DA:5F45 ревизии 00D1. Прямое чтение при закрытом WorkShop8 и пассивное при открытом.",
                    "Диагностика из трея. Копирование состояния мыши, HID-коллекций и входящих отчётов."
                },
                new[] { "Тайм-аут после первого показания увеличен до 90 секунд, чтобы процент не пропадал между редкими отчётами." }),
            new AppRelease("0.4.0", "09.12.2026", "Перемещение оверлея",
                "Панель можно оторвать от угла экрана и поставить в любое удобное место.",
                new[] {
                    "Перетаскивание мышью. Режим из меню трея с жёлтой рамкой и кнопкой завершения.",
                    "Горячая клавиша перемещения. Отдельное глобальное сочетание с сохранением в настройках."
                },
                new[] { "После перемещения восстанавливается прохождение кликов, а координаты ограничиваются рабочей областью экрана." }),
            new AppRelease("0.3.0", "09.12.2026", "Настройки и горячие клавиши",
                "Появились постоянные пользовательские настройки вместо фиксированного поведения после запуска.",
                new[] {
                    "Выбор угла экрана. Четыре положения панели на основном дисплее.",
                    "Глобальные сочетания. Показ и скрытие панели, включая составные варианты вроде Ctrl+H+6."
                },
                new[] { "Добавлены проверка занятых сочетаний, независимый сброс полей и совместимость с прежним форматом INI." }),
            new AppRelease("0.2.0", "09.12.2026", "Единое приложение",
                "Два отдельных индикатора объединены в один переносимый EXE и одну общую панель.",
                new[] {
                    "Общий оверлей. Razer и Bloody отображаются в двух строках одного окна.",
                    "Два числовых значка. Голубой для наушников и зелёный для мыши в одном процессе."
                },
                new[] { "Левый клик по любому значку управляет общей панелью, а правый открывает единое меню с выходом." }),
            new AppRelease("0.1.0", "09.12.2026", "Заряд Bloody напрямую по USB",
                "Мышь получила собственный числовой индикатор без чтения окна WorkShop8.",
                new[] {
                    "Поддержка Bloody 09DA:503E. Чтение служебных HID-отчётов и расчёт процента по напряжению.",
                    "Режимы питания. Разряд, активная зарядка и сигнал полного заряда."
                },
                new[] { "Собственная подписка корректно завершается при выходе и не оставляет приёмник в активном режиме телеметрии." }),
            new AppRelease("0.0.1", "09.12.2026", "Первый индикатор Razer",
                "Начало проекта: компактная панель поверх окон показывает заряд Barracuda X Chroma.",
                new[] {
                    "Заряд Razer Barracuda X Chroma. Чтение процента, состояния связи и зарядки через приёмник 2,4 ГГц.",
                    "Пассивная панель. Верхний уровень, сохранение фокуса и прохождение кликов.",
                    "Значок в трее. Скрытие, повторный показ и выход; прочерк при отсутствии данных."
                }, new string[0])
        };

        internal static string ReleaseDateRange
        {
            get
            {
                DateTime earliest = DateTime.MaxValue;
                DateTime latest = DateTime.MinValue;
                foreach (AppRelease release in Releases)
                {
                    DateTime date;
                    if (!DateTime.TryParseExact(release.Date, "dd.MM.yyyy", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out date))
                        continue;
                    if (date < earliest) earliest = date;
                    if (date > latest) latest = date;
                }

                if (earliest == DateTime.MaxValue)
                    return String.Empty;
                if (earliest.Year == latest.Year && earliest.Month == latest.Month)
                    return earliest.ToString("dd", CultureInfo.InvariantCulture) + "–" +
                        latest.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
                return earliest.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) + "–" +
                    latest.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
            }
        }
    }

    internal enum NocturneChangelogFilter
    {
        All,
        Features,
        Fixes
    }

    internal sealed class NocturneChangelogDialog : Form
    {
        private const int DesignWidth = 680;
        private const int DesignHeight = 622;
        private const int NcHitTestMessage = 0x0084;
        private const int ClientArea = 1;
        private const int CaptionArea = 2;
        private static readonly Color PageBack = Color.FromArgb(23, 27, 33);
        private static readonly Color NavBack = Color.FromArgb(20, 24, 29);
        private static readonly Color Line = Color.FromArgb(48, 53, 61);
        private static readonly Font TitleFont = new Font("Segoe UI Semibold", 17, FontStyle.Regular, GraphicsUnit.Pixel);
        private static readonly Font VersionFont = new Font("Segoe UI Semibold", 26, FontStyle.Regular, GraphicsUnit.Pixel);
        private static readonly Font HeadingFont = new Font("Segoe UI Semibold", 15, FontStyle.Regular, GraphicsUnit.Pixel);
        private static readonly Font BodyFont = new Font("Segoe UI", 14, FontStyle.Regular, GraphicsUnit.Pixel);
        private static readonly Font SmallFont = new Font("Segoe UI", 13, FontStyle.Regular, GraphicsUnit.Pixel);
        private static readonly Font SmallBoldFont = new Font("Segoe UI Semibold", 13, FontStyle.Regular, GraphicsUnit.Pixel);

        private readonly NocturneScrollPanel releaseNav = new NocturneScrollPanel {
            Bounds = new Rectangle(0, 134, 158, 445), BackColor = NavBack, AutoScroll = true, TabStop = false
        };
        private readonly NocturneScrollPanel releaseDetail = new NocturneScrollPanel {
            Bounds = new Rectangle(158, 134, 522, 445), BackColor = PageBack, AutoScroll = true, TabStop = false
        };
        private readonly NocturneScrollPanel timeline = new NocturneScrollPanel {
            Bounds = new Rectangle(0, 134, 680, 445), BackColor = PageBack, AutoScroll = true, TabStop = false,
            Visible = false
        };
        private readonly NocturneChangelogButton versionsButton = new NocturneChangelogButton {
            Text = "По версиям", Bounds = new Rectangle(3, 4, 98, 26), Selected = true
        };
        private readonly NocturneChangelogButton timelineButton = new NocturneChangelogButton {
            Text = "Лента", Bounds = new Rectangle(101, 4, 98, 26)
        };
        private readonly NocturneChangelogButton allButton = new NocturneChangelogButton {
            Text = "Все", Bounds = new Rectangle(456, 94, 49, 28), Selected = true
        };
        private readonly NocturneChangelogButton featuresButton = new NocturneChangelogButton {
            Text = "Новое", Bounds = new Rectangle(508, 94, 62, 28)
        };
        private readonly NocturneChangelogButton fixesButton = new NocturneChangelogButton {
            Text = "Исправления", Bounds = new Rectangle(573, 94, 102, 28), Warning = true
        };
        private AppRelease selectedRelease;
        private NocturneChangelogFilter filter;

        public NocturneChangelogDialog()
        {
            Text = "История изменений · " + AppChangelog.CurrentVersion;
            AccessibleName = "История изменений Peripheral Battery Overlay";
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.None;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = PageBack;
            ClientSize = new Size(DesignWidth, DesignHeight);
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);

            var captionClose = new NocturneDialogButton {
                Text = "×", Quiet = true, Bounds = new Rectangle(626, 23, 32, 32),
                AccessibleName = "Закрыть историю изменений", DialogResult = DialogResult.Cancel,
                Font = new Font("Segoe UI", 19, FontStyle.Regular, GraphicsUnit.Pixel)
            };
            captionClose.Click += delegate { Close(); };
            Controls.Add(captionClose);
            CancelButton = captionClose;

            var viewTrack = new NocturneSettingsCard {
                Bounds = new Rectangle(18, 92, 202, 34), Radius = 9, Dark = true, TabStop = false
            };
            viewTrack.Controls.Add(versionsButton);
            viewTrack.Controls.Add(timelineButton);
            Controls.Add(viewTrack);
            Controls.Add(allButton);
            Controls.Add(featuresButton);
            Controls.Add(fixesButton);

            versionsButton.Click += delegate { ShowTimeline(false); };
            timelineButton.Click += delegate { ShowTimeline(true); };
            allButton.Click += delegate { SetFilter(NocturneChangelogFilter.All); };
            featuresButton.Click += delegate { SetFilter(NocturneChangelogFilter.Features); };
            fixesButton.Click += delegate { SetFilter(NocturneChangelogFilter.Fixes); };

            BuildReleaseNavigation();
            Controls.Add(releaseNav);
            Controls.Add(releaseDetail);
            Controls.Add(timeline);
            selectedRelease = AppChangelog.Releases[0];
            RenderDetail();
            RenderTimeline();
        }

        private void BuildReleaseNavigation()
        {
            int y = 10;
            foreach (AppRelease release in AppChangelog.Releases)
            {
                var button = new NocturneReleaseButton(release) {
                    Bounds = new Rectangle(8, y, 132, 43),
                    Selected = release == AppChangelog.Releases[0]
                };
                button.Click += delegate { SelectRelease(release); };
                releaseNav.Controls.Add(button);
                y += 48;
            }
            releaseNav.AutoScrollMinSize = new Size(0, y + 10);
        }

        private void SelectRelease(AppRelease release)
        {
            selectedRelease = release;
            foreach (Control control in releaseNav.Controls)
            {
                var button = control as NocturneReleaseButton;
                if (button != null)
                    button.Selected = button.Release == release;
            }
            RenderDetail();
        }

        private void SetFilter(NocturneChangelogFilter value)
        {
            filter = value;
            allButton.Selected = value == NocturneChangelogFilter.All;
            featuresButton.Selected = value == NocturneChangelogFilter.Features;
            fixesButton.Selected = value == NocturneChangelogFilter.Fixes;
            RenderDetail();
            RenderTimeline();
        }

        private void ShowTimeline(bool show)
        {
            versionsButton.Selected = !show;
            timelineButton.Selected = show;
            releaseNav.Visible = !show;
            releaseDetail.Visible = !show;
            timeline.Visible = show;
            Invalidate();
            if (show)
            {
                RenderTimeline();
                timeline.BringToFront();
            }
            else
            {
                releaseNav.BringToFront();
                releaseDetail.BringToFront();
            }
        }

        private void RenderDetail()
        {
            ClearPanel(releaseDetail);
            AppRelease release = selectedRelease;
            releaseDetail.Controls.Add(MakeLabel("Версия " + release.Version, 23, 20, 350, 36, VersionFont, NocturneTheme.Ink));
            releaseDetail.Controls.Add(MakeLabel(release.Date, 382, 24, 117, 22, SmallFont,
                Color.FromArgb(112, 125, 136), ContentAlignment.MiddleRight));
            releaseDetail.Controls.Add(MakeLabel(release.Title, 23, 57, 476, 24, BodyFont, Color.FromArgb(180, 190, 199)));

            int summaryHeight = MeasureTextHeight(release.Summary, BodyFont, 452) + 22;
            var summary = new NocturneSettingsCard {
                Bounds = new Rectangle(23, 88, 476, summaryHeight), Radius = 10, TabStop = false
            };
            summary.Controls.Add(MakeLabel(release.Summary, 11, 7, 452, summaryHeight - 14, BodyFont,
                Color.FromArgb(157, 170, 159), ContentAlignment.TopLeft));
            releaseDetail.Controls.Add(summary);
            int summaryBottom = 88 + summaryHeight;
            int changesTop = summaryBottom + 20;
            int bottom = AddChanges(releaseDetail, release, 23, changesTop, 476);
            if (bottom < 0)
                bottom = filter == NocturneChangelogFilter.All ? summaryBottom :
                    AddEmptyFilter(releaseDetail, 23, changesTop, 476, filter);
            releaseDetail.AutoScrollMinSize = new Size(0, bottom + 24);
            releaseDetail.AutoScrollPosition = Point.Empty;
        }

        private void RenderTimeline()
        {
            ClearPanel(timeline);
            int y = 18;
            foreach (AppRelease release in AppChangelog.Releases)
            {
                if (filter == NocturneChangelogFilter.Features && release.Features.Length == 0 ||
                    filter == NocturneChangelogFilter.Fixes && release.Fixes.Length == 0)
                    continue;
                int start = y;
                bool current = release == AppChangelog.Releases[0];
                timeline.Controls.Add(MakeLabel("v" + release.Version, 40, y, 84, 25, HeadingFont, NocturneTheme.Ink));
                timeline.Controls.Add(MakeLabel(release.Title, 126, y + 1, 397, 23, BodyFont,
                    Color.FromArgb(170, 181, 190)));
                timeline.Controls.Add(MakeLabel(release.Date, 526, y + 2, 126, 21, SmallFont,
                    Color.FromArgb(110, 122, 133), ContentAlignment.MiddleRight));
                int bottom = AddChanges(timeline, release, 40, y + 34, 600);
                if (bottom < 0)
                    bottom = y + 24;
                y = bottom + 22;
                timeline.Controls.Add(new NocturneTimelineMarker(current) { Bounds = new Rectangle(15, start + 4, 12, 12) });
                if (y - start > 35)
                    timeline.Controls.Add(new Panel {
                        Bounds = new Rectangle(20, start + 22, 1, y - start - 30),
                        BackColor = Color.FromArgb(50, 58, 67), TabStop = false
                    });
            }
            timeline.AutoScrollMinSize = new Size(0, y + 4);
            timeline.AutoScrollPosition = Point.Empty;
        }

        private int AddChanges(Control parent, AppRelease release, int x, int y, int width)
        {
            int bottom = y;
            bool any = false;
            if (filter != NocturneChangelogFilter.Fixes && release.Features.Length > 0)
            {
                any = true;
                bottom = AddChangeGroup(parent, release.Features, false, x, bottom, width);
            }
            if (filter != NocturneChangelogFilter.Features && release.Fixes.Length > 0)
            {
                any = true;
                bottom = AddChangeGroup(parent, release.Fixes, true, x, bottom + (bottom > y ? 20 : 0), width);
            }
            return any ? bottom : -1;
        }

        private static int AddChangeGroup(Control parent, string[] items, bool fix, int x, int y, int width)
        {
            Color color = fix ? Color.FromArgb(228, 184, 116) : Color.FromArgb(169, 217, 138);
            string title = fix ? "ИСПРАВЛЕНО" : "НОВОЕ";
            parent.Controls.Add(MakeLabel(title + "  ·  " + items.Length, x, y, width, 22, SmallBoldFont, color));
            y += 29;
            foreach (string text in items)
            {
                int height = NocturneChangeItem.PreferredHeight(width, text);
                parent.Controls.Add(new NocturneChangeItem(text, fix) {
                    Bounds = new Rectangle(x, y, width, height), BackColor = PageBack
                });
                y += height + 7;
            }
            return y - 7;
        }

        private static int AddEmptyFilter(Control parent, int x, int y, int width,
            NocturneChangelogFilter filter)
        {
            string message = filter == NocturneChangelogFilter.Features
                ? "В этой версии нет новых функций."
                : "В этой версии нет исправлений.";
            parent.Controls.Add(MakeLabel(message, x, y, width, 36, BodyFont,
                NocturneTheme.Muted, ContentAlignment.MiddleLeft));
            return y + 36;
        }

        private static void ClearPanel(Panel panel)
        {
            panel.AutoScrollMinSize = Size.Empty;
            while (panel.Controls.Count > 0)
                panel.Controls[0].Dispose();
        }

        private static Label MakeLabel(string text, int x, int y, int width, int height, Font font, Color color,
            ContentAlignment align = ContentAlignment.MiddleLeft)
        {
            return new NocturneSettingsLabel {
                Text = text, Bounds = new Rectangle(x, y, width, height), Font = font,
                ForeColor = color, BackColor = Color.Transparent, TextAlign = align,
                AutoSize = false, AutoEllipsis = true, UseMnemonic = false
            };
        }

        private static int MeasureTextHeight(string text, Font font, int width)
        {
            return TextRenderer.MeasureText(text, font, new Size(width, 0),
                TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak).Height;
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            UpdateRegion();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            UpdateRegion();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            using (var brush = new LinearGradientBrush(ClientRectangle,
                Color.FromArgb(34, 39, 46), Color.FromArgb(21, 25, 31), 125f))
                e.Graphics.FillRectangle(brush, ClientRectangle);
            float scale = ClientSize.Width / (float)DesignWidth;
            using (var brush = new SolidBrush(Color.FromArgb(37, 55, 30)))
                NocturneTheme.FillRounded(e.Graphics, brush, Box(20, 21, 38, 38, scale), 11 * scale);
            NocturneIcons.Draw(e.Graphics, NocturneIcon.Replay, Box(29, 30, 20, 20, scale), NocturneTheme.Accent);
            NocturneSettingsText.DrawText(e.Graphics, "История изменений", TitleFont, Rect(70, 15, 210, 28, scale),
                NocturneTheme.Ink, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
            NocturneSettingsText.DrawText(e.Graphics, "Peripheral Battery Overlay · с первой версии 0.0.1", SmallFont,
                Rect(70, 42, 420, 21, scale), NocturneTheme.Muted,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
            string currentLabel = "v" + AppChangelog.CurrentVersion + " · текущая";
            int titleWidth = TextRenderer.MeasureText("История изменений", TitleFont,
                new Size(260, 32), TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width;
            int badgeTextWidth = TextRenderer.MeasureText(currentLabel, SmallBoldFont,
                new Size(300, 24), TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width;
            float badgeX = 70 + titleWidth + 18;
            float badgeWidth = badgeTextWidth + 16;
            using (var brush = new SolidBrush(Color.FromArgb(29, 43, 25)))
                NocturneTheme.FillRounded(e.Graphics, brush, Box(badgeX, 17, badgeWidth, 23, scale), 10 * scale);
            using (var pen = new Pen(Color.FromArgb(64, 91, 46)))
                NocturneTheme.DrawRounded(e.Graphics, pen, Box(badgeX, 17, badgeWidth, 23, scale), 10 * scale);
            NocturneSettingsText.DrawText(e.Graphics, currentLabel, SmallBoldFont,
                Rect(badgeX + 5, 17, badgeWidth - 10, 23, scale), Color.FromArgb(188, 233, 154),
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
                TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis);

            using (var pen = new Pen(Line))
            {
                e.Graphics.DrawLine(pen, 0, 79 * scale, ClientSize.Width, 79 * scale);
                e.Graphics.DrawLine(pen, 0, 133 * scale, ClientSize.Width, 133 * scale);
                if (releaseNav.Visible)
                    e.Graphics.DrawLine(pen, 157 * scale, 134 * scale, 157 * scale, 579 * scale);
                e.Graphics.DrawLine(pen, 0, 579 * scale, ClientSize.Width, 579 * scale);
                NocturneTheme.DrawRounded(e.Graphics, pen,
                    new RectangleF(.5f, .5f, ClientSize.Width - 1.5f, ClientSize.Height - 1.5f), 18 * scale);
            }
            DrawFooter(e.Graphics, scale);
        }

        private static void DrawFooter(Graphics graphics, float scale)
        {
            float nextLegend = DrawLegend(graphics, 20, 599, false, "Новая функция", scale);
            DrawLegend(graphics, nextLegend + 14, 599, true, "Исправление", scale);
            string count = FormatReleaseCount(AppChangelog.Releases.Length);
            string dateRange = AppChangelog.ReleaseDateRange;
            string footer = String.IsNullOrEmpty(dateRange) ? count : count + " · " + dateRange;
            NocturneSettingsText.DrawText(graphics, footer, SmallFont,
                Rect(450, 588, 210, 26, scale), Color.FromArgb(110, 122, 133),
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
        }

        private static float DrawLegend(Graphics graphics, float x, float y, bool fix, string text, float scale)
        {
            Color color = fix ? Color.FromArgb(242, 189, 106) : Color.FromArgb(169, 217, 138);
            using (var brush = new SolidBrush(color))
                graphics.FillEllipse(brush, x * scale, y * scale, 6 * scale, 6 * scale);
            int textWidth = TextRenderer.MeasureText(text, SmallFont, new Size(240, 24),
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width;
            NocturneSettingsText.DrawText(graphics, text, SmallFont,
                Rect(x + 11, 588, textWidth + 2, 28, scale), color,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
            return x + 13 + textWidth;
        }

        private static string FormatReleaseCount(int count)
        {
            int remainder100 = count % 100;
            int remainder10 = count % 10;
            string noun = remainder100 >= 11 && remainder100 <= 14 ? "версий" :
                remainder10 == 1 ? "версия" : remainder10 >= 2 && remainder10 <= 4 ? "версии" : "версий";
            return count + " " + noun;
        }

        protected override bool ProcessCmdKey(ref Message message, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                Close();
                return true;
            }
            return base.ProcessCmdKey(ref message, keyData);
        }

        protected override void WndProc(ref Message message)
        {
            base.WndProc(ref message);
            if (message.Msg != NcHitTestMessage || message.Result.ToInt32() != ClientArea)
                return;
            int raw = message.LParam.ToInt32();
            var point = PointToClient(new Point((short)(raw & 0xffff), (short)(raw >> 16)));
            if (point.Y < 80 * ClientSize.Width / DesignWidth)
                message.Result = new IntPtr(CaptionArea);
        }

        private void UpdateRegion()
        {
            if (ClientSize.Width <= 0 || ClientSize.Height <= 0)
                return;
            Region previous = Region;
            float scale = ClientSize.Width / (float)DesignWidth;
            using (GraphicsPath path = NocturneTheme.Rounded(
                new RectangleF(0, 0, ClientSize.Width, ClientSize.Height), 18 * scale))
                Region = new Region(path);
            if (previous != null)
                previous.Dispose();
        }

        private static RectangleF Box(float x, float y, float width, float height, float scale)
        {
            return new RectangleF(x * scale, y * scale, width * scale, height * scale);
        }

        private static Rectangle Rect(float x, float y, float width, float height, float scale)
        {
            return new Rectangle((int)(x * scale), (int)(y * scale), (int)(width * scale), (int)(height * scale));
        }
    }

    internal sealed class NocturneChangelogButton : NocturneSettingsClickable
    {
        private bool selected;
        internal bool Selected
        {
            get { return selected; }
            set { selected = value; Invalidate(); }
        }
        internal bool Warning { get; set; }

        public NocturneChangelogButton()
        {
            Font = new Font("Segoe UI Semibold", 13, FontStyle.Regular, GraphicsUnit.Pixel);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Color background = Selected ? Warning ? Color.FromArgb(50, 43, 30) : Color.FromArgb(34, 48, 28) :
                Hovered ? Color.FromArgb(43, 49, 57) : Color.Transparent;
            if (background.A > 0)
            {
                using (var brush = new SolidBrush(background))
                    NocturneTheme.FillRounded(e.Graphics, brush, new RectangleF(.5f, .5f, Width - 1, Height - 1), 7);
            }
            if (Focused)
            {
                using (var pen = new Pen(NocturneTheme.Accent))
                    NocturneTheme.DrawRounded(e.Graphics, pen, new RectangleF(.5f, .5f, Width - 1, Height - 1), 7);
            }
            Color foreground = Selected ? Warning ? Color.FromArgb(242, 208, 155) : Color.FromArgb(217, 242, 196) :
                Hovered ? NocturneTheme.Ink : NocturneTheme.Muted;
            NocturneSettingsText.DrawText(e.Graphics, Text, Font, ClientRectangle, foreground,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
                TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    internal sealed class NocturneReleaseButton : NocturneSettingsClickable
    {
        private static readonly Font VersionFont = new Font("Segoe UI Semibold", 13, FontStyle.Regular, GraphicsUnit.Pixel);
        private static readonly Font DateFont = new Font("Segoe UI", 12, FontStyle.Regular, GraphicsUnit.Pixel);
        internal readonly AppRelease Release;
        private bool selected;
        internal bool Selected
        {
            get { return selected; }
            set { selected = value; Invalidate(); }
        }

        internal NocturneReleaseButton(AppRelease release)
        {
            Release = release;
            AccessibleName = "Версия " + release.Version + ", " + release.Title;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            if (Selected || Hovered || Focused)
            {
                Color background = Selected ? Color.FromArgb(35, 50, 28) : Color.FromArgb(38, 44, 51);
                using (var brush = new SolidBrush(background))
                    NocturneTheme.FillRounded(e.Graphics, brush, new RectangleF(.5f, .5f, Width - 1, Height - 1), 9);
                if (Focused)
                {
                    using (var pen = new Pen(NocturneTheme.Accent))
                        NocturneTheme.DrawRounded(e.Graphics, pen, new RectangleF(.5f, .5f, Width - 1, Height - 1), 9);
                }
            }
            NocturneSettingsText.DrawText(e.Graphics, "v" + Release.Version, VersionFont, new Rectangle(9, 4, Width - 28, 20),
                Selected ? Color.FromArgb(225, 244, 209) : NocturneTheme.Muted,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
            NocturneSettingsText.DrawText(e.Graphics, Release.Date, DateFont, new Rectangle(9, 22, Width - 18, 17),
                Selected ? Color.FromArgb(140, 164, 123) : Color.FromArgb(101, 113, 124),
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
            if (Release == AppChangelog.Releases[0])
                using (var brush = new SolidBrush(NocturneTheme.Accent))
                    e.Graphics.FillEllipse(brush, Width - 13, 19, 5, 5);
        }
    }

    internal sealed class NocturneChangeItem : Control
    {
        private static readonly Font ItemFont = new Font("Segoe UI", 14, FontStyle.Regular, GraphicsUnit.Pixel);
        private readonly bool fix;

        internal NocturneChangeItem(string text, bool fix)
        {
            Text = text;
            Font = ItemFont;
            this.fix = fix;
            AccessibleRole = AccessibleRole.ListItem;
            AccessibleName = (fix ? "Исправление. " : "Новая функция. ") + text;
            TabStop = false;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
        }

        internal static int PreferredHeight(int width, string text)
        {
            int textHeight = TextRenderer.MeasureText(text, ItemFont, new Size(width - 58, 0),
                TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak).Height;
            return Math.Max(42, textHeight + 20);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.Clear(BackColor);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            using (var brush = new SolidBrush(Color.FromArgb(28, 33, 39)))
                NocturneTheme.FillRounded(e.Graphics, brush, new RectangleF(.5f, .5f, Width - 1, Height - 1), 10);
            using (var pen = new Pen(Color.FromArgb(45, 51, 59)))
                NocturneTheme.DrawRounded(e.Graphics, pen, new RectangleF(.5f, .5f, Width - 1, Height - 1), 10);
            Color accent = fix ? Color.FromArgb(242, 189, 106) : NocturneTheme.Accent;
            using (var brush = new SolidBrush(Color.FromArgb(24, accent)))
                NocturneTheme.FillRounded(e.Graphics, brush, new RectangleF(11, 11, 20, 20), 6);
            NocturneIcons.Draw(e.Graphics, fix ? NocturneIcon.Reset : NocturneIcon.Plus,
                new RectangleF(15, 15, 12, 12), accent);
            NocturneSettingsText.DrawText(e.Graphics, Text, ItemFont, new Rectangle(43, 8, Width - 55, Height - 16),
                Color.FromArgb(198, 207, 214), TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak |
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    internal class NocturneScrollPanel : Panel
    {
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr window, string subAppName, string subIdList);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            SetWindowTheme(Handle, "DarkMode_Explorer", null);
        }
    }

    internal sealed class NocturneVerticalScrollPanel : NocturneScrollPanel
    {
        protected override void AdjustFormScrollbars(bool displayScrollbars)
        {
            base.AdjustFormScrollbars(displayScrollbars);
            HorizontalScroll.Visible = false;
            VerticalScroll.Visible = AutoScroll && AutoScrollMinSize.Height > ClientSize.Height;
        }
    }

    internal sealed class NocturneTimelineMarker : Control
    {
        private readonly bool current;
        internal NocturneTimelineMarker(bool current)
        {
            this.current = current;
            TabStop = false;
            SetStyle(ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            if (current)
                using (var brush = new SolidBrush(Color.FromArgb(30, NocturneTheme.Accent)))
                    e.Graphics.FillEllipse(brush, -4, -4, Width + 8, Height + 8);
            using (var brush = new SolidBrush(current ? NocturneTheme.Accent : Color.FromArgb(101, 114, 125)))
                e.Graphics.FillEllipse(brush, 1, 1, Width - 2, Height - 2);
        }
    }
}
