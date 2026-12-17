//! Porte de `PowerPlanSettings.ParseQuery` e `PowerCfgParser.ParseList` (C#).
//! Usa só GUIDs, o nome entre parênteses, o '*' e os números 0x..., então vale em qualquer idioma do Windows.

use std::collections::HashMap;

/// Primeiro GUID (8-4-4-4-12 hexadecimais) da linha, em minúsculas.
pub fn find_guid(line: &str) -> Option<(usize, String)> {
    let b = line.as_bytes();
    if b.len() < 36 {
        return None;
    }
    'start: for i in 0..=b.len() - 36 {
        for (j, &c) in b[i..i + 36].iter().enumerate() {
            let ok = if matches!(j, 8 | 13 | 18 | 23) { c == b'-' } else { c.is_ascii_hexdigit() };
            if !ok {
                continue 'start;
            }
        }
        return Some((i, line[i..i + 36].to_ascii_lowercase()));
    }
    None
}

/// Número `0x` de 1 a 8 dígitos no fim da linha (o índice atual, mínimo, máximo ou incremento).
fn hex_at_end(line: &str) -> Option<u32> {
    let t = line.trim_end();
    let pos = t.rfind("0x")?;
    let digits = &t[pos + 2..];
    if digits.is_empty() || digits.len() > 8 || !digits.bytes().all(|c| c.is_ascii_hexdigit()) {
        return None;
    }
    u32::from_str_radix(digits, 16).ok()
}

/// Saída de `powercfg /qh <plano>`: para cada GUID, os dois últimos números 0x do bloco são AC (tomada) e DC (bateria).
pub fn parse_query(output: &str) -> HashMap<String, (u32, u32)> {
    let mut result = HashMap::new();
    let mut current: Option<String> = None;
    let mut hex: Vec<u32> = Vec::new();
    let mut flush = |current: &Option<String>, hex: &mut Vec<u32>| {
        if let (Some(guid), [.., ac, dc]) = (current, hex.as_slice()) {
            result.insert(guid.clone(), (*ac, *dc));
        }
        hex.clear();
    };
    for raw in output.lines() {
        if let Some((_, guid)) = find_guid(raw) {
            flush(&current, &mut hex);
            current = Some(guid);
            continue;
        }
        if current.is_some()
            && let Some(v) = hex_at_end(raw)
        {
            hex.push(v);
        }
    }
    flush(&current, &mut hex);
    result
}

#[derive(Debug, PartialEq, Eq)]
pub struct PowerScheme {
    pub guid: String,
    pub name: String,
    pub active: bool,
}

/// Saída de `powercfg /list`.
pub fn parse_list(output: &str) -> Vec<PowerScheme> {
    output
        .lines()
        .filter_map(|line| {
            let (pos, guid) = find_guid(line)?;
            let rest = line[pos + 36..].trim();
            let active = rest.ends_with('*');
            let rest = rest.trim_end_matches('*').trim();
            let name = rest.strip_prefix('(').and_then(|r| r.strip_suffix(')')).unwrap_or("").trim().to_string();
            Some(PowerScheme { guid, name, active })
        })
        .collect()
}

#[cfg(test)]
mod tests {
    use super::*;

    const PERFBOOSTMODE: &str = "be337238-0d82-4146-a960-4f3749d470c7";
    const PROCTHROTTLEMIN: &str = "893dee8e-2bef-41e0-89c6-b55d0929964c";

    #[test]
    fn en_us_enumerado_e_faixa() {
        let r = parse_query(include_str!("../fixtures/powercfg-qh-en-US.txt"));
        assert_eq!(r[PERFBOOSTMODE], (2, 1));
        assert_eq!(r[PROCTHROTTLEMIN], (5, 5)); // mínimo/máximo/incremento ficam antes e não contam
        assert!(!r.contains_key("54533251-82be-4824-96c1-47b60b740d00")); // subgrupo sem índice próprio
    }

    #[test]
    fn pt_br_da_o_mesmo_resultado() {
        let en = parse_query(include_str!("../fixtures/powercfg-qh-en-US.txt"));
        let pt = parse_query(include_str!("../fixtures/powercfg-qh-pt-BR.txt"));
        assert_eq!(en, pt);
    }

    #[test]
    fn crlf_e_lixo_nao_quebram() {
        let r = parse_query("Power Setting GUID: BE337238-0D82-4146-A960-4F3749D470C7  (x)\r\n  Current AC Power Setting Index: 0x00000000\r\n  Current DC Power Setting Index: 0x0000000g\r\n");
        assert!(r.is_empty()); // só um número válido: bloco incompleto é ignorado, como no C#
        assert!(parse_query("").is_empty());
        assert!(parse_query("0x00000001\n0x00000002").is_empty()); // números sem GUID antes
    }

    #[test]
    fn lista_de_planos() {
        let l = parse_list("Existing Power Schemes (* Active)\n-----\nPower Scheme GUID: 381b4222-f694-41f0-9685-ff5bb260df2e  (Balanced) *\nPower Scheme GUID: 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c  (High performance)\n");
        assert_eq!(l.len(), 2);
        assert!(l[0].active && l[0].name == "Balanced");
        assert!(!l[1].active && l[1].name == "High performance");
    }
}
