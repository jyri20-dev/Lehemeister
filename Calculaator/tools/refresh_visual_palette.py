"""Apply the curated colour system to existing semantic brushes, preserving keys.

27.10.2026: üks aktsent (sinine #1570C8, teal välja). Paletid on pärast seda ka käsitsi täpsustatud (tumeda teema teksti
hierarhia, heleda teema hallid AA kontrastiga, lõuend #0A0F15) – enne skripti uuesti jooksutamist võrdle tulemust praeguste
Themes/Theme.Palette.*.xaml failidega."""
from pathlib import Path
import re

root = Path(__file__).resolve().parents[1] / 'src/Calculaator.App'
named = {
    'AccentBrush': ('#1570C8', '#6CB2F7'), 'Accent2Brush': ('#0D5BA3', '#1570C8'),
    'AccentLightBrush': ('#E3EFFC', '#1E3A57'), 'BgBrush': ('#F3F6FA', '#142130'),
    'PanelBrush': ('#FFFFFF', '#1B2B3D'), 'Panel2Brush': ('#F8FAFD', '#223448'),
    'SidebarBrush': ('#F8FBFE', '#172638'), 'SidebarActiveBrush': ('#E3EFFC', '#1E3A57'),
    'SidebarHoverBrush': ('#F0F6FD', '#20354B'), 'TextBrush': ('#172B42', '#EDF4FC'),
    'Text2Brush': ('#40546B', '#CDD9E8'), 'MutedBrush': ('#586B80', '#9FB1C5'),
    'BorderBrush': ('#D9E3EE', '#425870'), 'BorderFocusBrush': ('#1570C8', '#6CB2F7'),
    'RowAltBrush': ('#F5F9FD', '#203246'), 'SuccessBrush': ('#15803D', '#86EFAC'),
    'SuccessBgBrush': ('#DCFCE7', '#193F35'), 'WarningBrush': ('#92400E', '#FCD08C'),
    'WarningBgBrush': ('#FFF3DA', '#443724'), 'DangerBrush': ('#B91C1C', '#FCA5A5'),
    'DangerBgBrush': ('#FEE2E2', '#452C35'),
    'AttentionBgBrush': ('#FED7AA', '#7C2D12'), 'AttentionBrush': ('#9A3412', '#FED7AA'),
}
states = {
    'TableHeaderBrush': ('#EAF2FA', '#263D54'), 'TableHeaderTextBrush': ('#243E59', '#EDF4FC'),
    'TableHeaderBorderBrush': ('#D9E3EE', '#425870'), 'TableSelectedBrush': ('#E3EFFC', '#1E3A57'),
    'TableSelectedTextBrush': ('#172B42', '#EDF4FC'), 'TableHoverBrush': ('#EDF5FC', '#263D54'),
}
for mode in ('Light', 'Dark'):
    dark = mode == 'Dark'
    def replace(m):
        key, old = m[1], m[2]
        short = key.removeprefix('Theme.')
        if short.startswith('Named.'):
            color = named[short[6:]][dark]
        elif short in states:
            color = states[short][dark]
        elif any(s in short for s in ('HoverBackground', 'PressedBackground', 'HoverBorderBrush')):
            color = ('#CFE4F2' if 'Pressed' in short else '#EAF3FA') if not dark else ('#2D4B64' if 'Pressed' in short else '#263D54')
            if 'BorderBrush' in short: color = '#90B5CD' if not dark else '#6CB2F7'
        else:
            role, _, literal = short.partition('.')
            color = '#' + literal
            if not re.fullmatch(r'#[0-9A-F]{6}', color): color = old
            if dark:
                neutral = {'#202020':'#1B2B3D', '#303030':'#223448', '#626262':'#425870', '#E6E6E6':'#CDD9E8', '#454545':'#176A80', '#444B52':'#25485E'}
                color = neutral.get(old, old)
                if role == 'Foreground':
                    if literal in ('FFFFFF','F1F5F9','E6EDF3'): color = '#FFFFFF'
                    elif literal in ('15803D','16A34A','34D399','3FB950','86EFAC','176358','0F766E'): color = '#86EFAC'
                    elif literal in ('92400E','9A4D14','B45309','C2410C','D97706','FDE68A'): color = '#FCD08C'
                    elif literal in ('0078D4','0369A1','0C5DB0','145EAA','1570C8','1D4ED8','3B82F6','60B4FF','7DD3FC','93C5FD'): color = '#93C5FD'
                if role == 'Background' and literal in ('1570C8','0D5BA3','15803D','16A34A'): color = '#' + literal
                if role == 'Background' and literal in ('DCFCE7','F0FDF4'): color = '#193F35'
                if role == 'Background' and literal in ('FFF3E5','FFF7ED'): color = '#443724'
            elif role == 'Foreground' and literal == '16A34A': color = '#15803D'
        return f'<SolidColorBrush x:Key="{key}" Color="{color}"/>'
    path = root / f'Themes/Theme.Palette.{mode}.xaml'
    source = path.read_text(encoding='utf-8')
    source = re.sub(r'<SolidColorBrush x:Key="([^"]+)" Color="([^"]+)"/>', replace, source)
    source = source.replace('neutral Windows palette', 'curated blue, teal and semantic status palette')
    path.write_text(source, encoding='utf-8')
