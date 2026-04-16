namespace Jakwar

open System
open System.Text.Json

module JsonHelpers =
    let tryGetProperty (name: string) (element: JsonElement) =
        let mutable value = Unchecked.defaultof<JsonElement>
        if element.ValueKind = JsonValueKind.Object && element.TryGetProperty(name, &value) then
            Some value
        else
            None

    let getStringOrDefault (name: string) (fallback: string) (element: JsonElement) =
        match tryGetProperty name element with
        | Some value when value.ValueKind = JsonValueKind.String -> value.GetString() |> Option.ofObj |> Option.defaultValue fallback
        | Some value when value.ValueKind = JsonValueKind.Number -> value.ToString()
        | Some value when value.ValueKind = JsonValueKind.True -> "true"
        | Some value when value.ValueKind = JsonValueKind.False -> "false"
        | _ -> fallback

    let getBoolOrDefault (name: string) (fallback: bool) (element: JsonElement) =
        match tryGetProperty name element with
        | Some value when value.ValueKind = JsonValueKind.True -> true
        | Some value when value.ValueKind = JsonValueKind.False -> false
        | Some value when value.ValueKind = JsonValueKind.String ->
            match Boolean.TryParse(value.GetString()) with
            | true, parsed -> parsed
            | _ -> fallback
        | _ -> fallback

    let getIntOrDefault (name: string) (fallback: int) (element: JsonElement) =
        match tryGetProperty name element with
        | Some value when value.ValueKind = JsonValueKind.Number ->
            match value.TryGetInt32() with
            | true, parsed -> parsed
            | _ -> fallback
        | Some value when value.ValueKind = JsonValueKind.String ->
            match Int32.TryParse(value.GetString()) with
            | true, parsed -> parsed
            | _ -> fallback
        | _ -> fallback

    let getStringArrayOrEmpty (name: string) (element: JsonElement) =
        match tryGetProperty name element with
        | Some value when value.ValueKind = JsonValueKind.Array ->
            value.EnumerateArray()
            |> Seq.choose (fun item ->
                match item.ValueKind with
                | JsonValueKind.String -> item.GetString() |> Option.ofObj
                | JsonValueKind.Number -> Some(item.ToString())
                | _ -> None)
            |> Seq.toArray
        | Some value when value.ValueKind = JsonValueKind.String ->
            [| value.GetString() |> Option.ofObj |> Option.defaultValue String.Empty |]
        | _ -> [||]

    let asArray (element: JsonElement) =
        match element.ValueKind with
        | JsonValueKind.Array -> element.EnumerateArray() |> Seq.toArray
        | JsonValueKind.Object -> [| element |]
        | _ -> [||]
