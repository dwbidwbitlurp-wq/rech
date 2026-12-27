// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Globalization;
using System.IO;

namespace Rech {
// UI only. Never change thread culture, recognizer codes, or stored entry statuses.
internal static class Ui {
    const string FileName="ui-language.txt";
    public static string Preference {get;private set;}
    public static bool Russian {get;private set;}
    public static bool UsesRussian(string languageTag){
        // Match the primary language only, not a script or region (e.g. en-RU).
        switch(languageTag.Split('-')[0].ToLowerInvariant()){
            case "ru": case "uk": case "be": case "kk": case "ky":
            case "uz": case "hy": case "az": case "tg": case "tk":return true;
            default:return false;
        }
    }
    static void Apply(string code){
        Preference=code;
        Russian=code=="ru" || (code==null && UsesRussian(CultureInfo.CurrentUICulture.Name));
    }
    // Missing or malformed preferences follow the Windows display language.
    public static void Load(string root){
        Apply(null);
        try {
            var file=new FileInfo(Path.Combine(root,FileName));
            if(!file.Exists || (file.Attributes&FileAttributes.ReparsePoint)!=0 || file.Length>32)return;
            string code=File.ReadAllText(file.FullName).Trim();
            if(code=="ru" || code=="en")Apply(code);
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    public static void Save(string root,string code){
        if(code!=null && code!="ru" && code!="en")throw new ArgumentOutOfRangeException("code");
        WritePreference(Path.Combine(root,FileName),code);
        Apply(code);
    }
    // Publish a single change only after the new contents are safely on disk.
    internal static void WritePreference(string path,string value){
        if(value==null){File.Delete(path);return;}
        string temp=path+"."+Guid.NewGuid().ToString("N");
        var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        try {
            using(file){
                byte[] data=System.Text.Encoding.UTF8.GetBytes(value);
                file.Write(data,0,data.Length);file.Flush(true);
            }
            if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
        }catch{File.Delete(temp);throw;}
    }
    static string T(string ru,string en){return Russian?ru:en;}
    static CultureInfo Culture {get{return CultureInfo.GetCultureInfo(T("ru-RU","en-US"));}}
    public static string When(DateTime time){
        DateTime today=DateTime.Today;
        string day=time.Date==today?Today:time.Date==today.AddDays(-1)?Yesterday:time.ToString(T("d MMM","MMM d"),Culture);
        return day+", "+time.ToString("HH:mm",Culture);
    }
    public static string AudioUntil(DateTime time){return AudioPrefix+time.ToString(T("dd.MM, HH:mm","MMM d, HH:mm"),Culture);}

    // Tray and startup
    public static string App {get{return T("Речь","Rech");}}
    public static string StartupError {get{return T("Не удалось запустить диктовку. Проверьте доступ к локальному хранилищу и повторите запуск.","Could not start dictation. Check access to local storage and try again.");}}
    public static string HistoryTitle {get{return T("История","History");}}
    public static string SettingsTitle {get{return T("Настройки","Settings");}}
    public static string HoldKey {get{return T("Удерживать для диктовки","Hold to dictate");}}
    public static string Appearance {get{return T("Тема","Theme");}}
    public static string Light {get{return T("Светлая","Light");}}
    public static string Dark {get{return T("Тёмная","Dark");}}
    public static string SettingsBusy {get{return T("Настройки доступны после распознавания","Settings available after transcription");}}
    public static string SettingsHint {get{return T("Изменения сохраняются автоматически","Changes are saved automatically");}}
    public static string InterfaceLanguage(string code){return code==null?SystemLanguage:code=="ru"?"Русский":"English";}
    public static string Recognition {get{return T("Язык распознавания","Recognition language");}}
    public static string SpeechLanguage(string code){
        switch(code){
            case "ru":return T("Русский","Russian");
            case "en":return T("Английский","English");
            case "uk":return T("Украинский","Ukrainian");
            default:return Auto;
        }
    }
    public static string Auto {get{return T("Авто · RU / EN / UK","Auto · RU / EN / UK");}}
    public static string Interface {get{return T("Язык интерфейса","Interface language");}}
    public static string SystemLanguage {get{return T("Как в Windows","Use Windows language");}}
    public static string LanguageError {get{return T("Язык не сохранён","Could not save the language");}}
    public static string AutoInsert {get{return T("Вставлять в исходное окно","Insert into the original window");}}
    public static string SettingError {get{return T("Не удалось сохранить настройку","Could not save the setting");}}
    public static string LoginLabel {get{return T("Запускать при входе","Start at login");}}
    public static string LoginUnknown {get{return T("Автозапуск недоступен","Login setting unavailable");}}
    public static string LoginError {get{return T("Не удалось изменить автозапуск","Could not change login setting");}}
    public static string Captions {get{return T("Показывать текст при диктовке","Show text while dictating");}}
    public static string Pause {get{return T("Пауза","Pause");}}
    public static string Paused {get{return T("Речь  ·  на паузе","Rech  ·  paused");}}
    public static string Help {get{return T("Как пользоваться","How to use Rech");}}
    public static string HelpError {get{return T("Не удалось открыть справку","Could not open help");}}
    public static string Exit {get{return T("Выход","Exit");}}
    public static string Damaged {get{return T("Часть истории повреждена  ·  проверьте записи","History damaged  ·  check your recordings");}}
    public static string InterruptedEntry {get{return T("В истории есть прерванная запись","Interrupted recording in history");}}
    public static string HistoryError {get{return T("Проверьте доступ к истории","Check access to history");}}
    public static string Retrying {get{return T("Повторное распознавание…","Transcribing again…");}}
    public static string CapsError {get{return T("Windows не разрешила переключить регистр","Windows blocked Caps Lock");}}
    public static string Transcribing {get{return T("Идёт расшифровка","Transcribing");}}
    public static string TrayRecording {get{return T("Речь  ·  запись","Rech  ·  recording");}}
    public static string RecordingNow {get{return T("Идёт запись…","Recording…");}}
    public static string DraftError {get{return T("Не удалось создать защищённый черновик","Could not create an encrypted draft");}}
    public static string Stopped {get{return T("Остановлено  ·  оригинал сохранён","Stopped  ·  original kept");}}
    public static string RetryFailed {get{return T("Не удалось распознать  ·  оригинал сохранён","Transcription failed  ·  original kept");}}
    public static string Done {get{return T("Готово  ·  текст сохранён","Done  ·  text saved");}}

    // Overlay
    public static string Navigation {get{return T("Клавиша навигации","Navigation key pressed");}}
    public static string InsertError {get{return T("Не удалось вставить","Could not insert text");}}
    public static string SaveError {get{return T("Сбой сохранения  ·  проверьте историю","Could not save  ·  check history");}}
    public static string MicOff {get{return T("Микрофон отключён  ·  черновик сохранён","Microphone disconnected  ·  draft saved");}}
    public static string CheckMic {get{return T("Проверьте микрофон и доступ Windows","Check your mic and Windows permissions");}}
    public static string Silent {get{return T("Нет звука","No audio");}}
    public static string Short {get{return T("Короткая запись  ·  открыть","Short recording  ·  open");}}
    public static string Quiet {get{return T("Очень тихо  ·  открыть","Very quiet  ·  open");}}
    public static string OpenDraft {get{return T("Остался черновик  ·  открыть","Draft saved  ·  open");}}
    public static string NoText {get{return T("Нет текста  ·  открыть запись","No text  ·  open recording");}}
    public static string DraftSaved {get{return T("Черновик сохранён без вставки","Draft saved without inserting text");}}
    public static string Saved {get{return T("Сохранено в истории","Saved to history");}}
    public static string OpenText {get{return T("  ·  открыть текст","  ·  open text");}}
    public static string SaveFailed {get{return T("Не удалось сохранить","Could not save");}}
    public static string NoMic {get{return T("Нет микрофона","No microphone");}}
    public static string Checking {get{return T("Проверяю запись…","Checking recording…");}}
    public static string SavingAudio {get{return T("Сохраняю звук для повтора","Saving audio to try again");}}
    public static string TimeLimit {get{return T("До лимита меньше минуты","Less than a minute left");}}

    // Input protection
    public static string CapsBindError {get{return T("Не удалось назначить Caps Lock.","Could not register Caps Lock.");}}
    public static string WindowChanged {get{return T("Другое окно","Window changed");}}
    public static string FieldChanged {get{return T("Другое поле ввода","Input field changed");}}
    public static string NoField {get{return T("Нет доступного поля","No input field available");}}
    public static string InsertOff {get{return T("Автовставка выключена","Auto-insert is off");}}
    public static string WindowUnverified {get{return T("Не удалось проверить окно","Could not verify window");}}
    public static string CheckField {get{return T("Проверьте поле ввода","Check the input field");}}
    public static string ReadOnly {get{return T("Поле защищено от ввода","Input blocked for this field");}}
    public static string Protected {get{return T("Защищённое поле","Protected field");}}
    public static string FieldUnverified {get{return T("Не удалось проверить поле","Could not verify input field");}}

    // History
    public static string HistoryWindow {get{return T("Речь  ·  История диктовки","Rech  ·  Dictation history");}}
    public static string All {get{return T("Все","All");}}
    public static string AllHint {get{return T("Все записи","All recordings");}}
    public static string Drafts {get{return T("Черновики","Drafts");}}
    public static string DraftsHint {get{return T("Только черновики","Drafts only");}}
    public static string Search {get{return T("Поиск","Search");}}
    public static string Minimize {get{return T("Свернуть","Minimize");}}
    public static string Close {get{return T("Закрыть","Close");}}
    public static string Back {get{return T("К списку","Back to list");}}
    public static string CloseSearch {get{return T("Закрыть поиск","Close search");}}
    public static string Copy {get{return T("Копировать","Copy");}}
    public static string CopyHint {get{return T("Скопировать текст","Copy text");}}
    public static string DeleteHint {get{return T("Удалить запись","Delete recording");}}
    public static string Retry {get{return T("Распознать заново","Transcribe again");}}
    public static string RetryHint {get{return T("Повторить из сохранённого звука","Transcribe the saved audio again");}}
    public static string SearchHint {get{return T("Поиск по тексту","Search transcripts");}}
    public static string BodyHint {get{return T("Текст диктовки","Dictated text");}}
    public static string Recording {get{return T("Идёт запись","Recording");}}
    public static string Interrupted {get{return T("Прервано","Interrupted");}}
    public static string Incomplete {get{return T("Неполный текст","Partial transcript");}}
    public static string Empty {get{return T("Без текста","No text");}}
    public static string Draft {get{return T("Черновик","Draft");}}
    public static string Retried {get{return T("Повторно","Retranscribed");}}
    public static string Today {get{return T("Сегодня","Today");}}
    public static string Yesterday {get{return T("Вчера","Yesterday");}}
    static string AudioPrefix {get{return T("Звук до ","Audio available until ");}}
    public static string NotFound {get{return T("Ничего не найдено","No results");}}
    public static string NoDrafts {get{return T("Нет черновиков","No drafts");}}
    public static string NoHistory {get{return T("Здесь появятся диктовки","Your dictations will appear here");}}
    public static string Transcribe {get{return T("Распознать запись","Transcribe recording");}}
    public static string Missing {get{return T("Нет записи","No recording");}}
    public static string TryAgain {get{return T("Текста пока нет. Попробуйте распознать сохранённую запись заново.","No text yet. Try transcribing the saved recording again.");}}
    public static string NoAudio {get{return T("Нет текста или звука. Проверьте микрофон.","No text or audio. Check your microphone.");}}
    public static string SelectionCopied {get{return T("Фрагмент скопирован","Selection copied");}}
    public static string Copied {get{return T("Скопировано","Copied");}}
    public static string ClipboardBusy {get{return T("Буфер обмена занят","Clipboard busy");}}
    public static string DeleteTitle {get{return T("Удалить запись?","Delete recording?");}}
    public static string DeletePrompt {get{return T("Удалить текст и резервную запись?\nЭто действие нельзя отменить.","Delete the text and backup recording?\nThis cannot be undone.");}}
    public static string Cancel {get{return T("Отмена","Cancel");}}
    public static string Delete {get{return T("Удалить","Delete");}}
    public static string DeleteError {get{return T("Не удалось удалить запись","Could not delete recording");}}
}
}
