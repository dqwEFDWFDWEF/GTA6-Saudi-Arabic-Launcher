# ملفات الترجمة - GTA VI (عربي فصيح كامل)
# ==========================================

هذي كل نصوص اللعبة (579,496 سطر) مرتّبة عشان تعدّلها بسهولة.

## طريقة التعديل
- افتح أي ملف .tsv (يفتح بـ Excel أو VS Code أو Notepad).
- الأعمدة مفصولة بـ TAB وبالترتيب:
  hash	category	group	label	english	arabic	source
- عدّل عمود **arabic** فقط (العمود السادس).
- لا تغيّر عمود hash ولا ترتيب الأعمدة.
- رموز خاصة لازم تبقى مثل ما هي: ~n~ (سطر جديد) و ~INPUT_*~ (أزرار) و ~1~ ~a~ (متغيّرات) و <b>...</b>.
- بعد التعديل: افتح اللانشر واضغط "استيراد تعديلاتي" واختر الملف/الملفات اللي عدّلتها،
  أو شغّل أداة البناء FullPackBuilder لإعادة توليد الحزمة كاملة.

## الملفات
- ui.tsv               : نصوص الواجهة والقوائم (HUD/menus/settings)
- speaker_names.tsv    : أسماء الشخصيات
- social.tsv           : نصوص السوشال/الويب داخل اللعبة
- dialogue/dialogue_01.tsv .. dialogue_10.tsv : كل الحوارات (مقسّمة لملفات ~50 ألف سطر)
- other.tsv            : أي تصنيف آخر

## المصدر (source)
- msa      : عربي فصيح من حزمة الترجمة الأساسية
- manual   : تعديل يدوي منك (بعد الاستيراد)
- english_fallback : ما لقيناه في حزمة الأساس (يبقى إنجليزي حتى تعدّله)

## إعادة بناء الحزمة بعد التعديل
من مجلد المشروع:
  dotnet run --project Tools\FullPackBuilder -- "C:\Users\abdul\AppData\Local\Temp\opencode\gta6\en-US.tsv" "C:\Users\abdul\AppData\Local\Temp\opencode\gta6\msa_base.bin" "Assets\ar_strings_packed.bin" "Translation" "Translation\my_overrides.tsv"

(ملف my_overrides.tsv اختياري: hash<TAB>النص العربي)
