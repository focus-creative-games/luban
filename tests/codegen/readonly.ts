import { TbItem, TbScore } from "./schema"

export function checkTypes(table: TbItem, scores: TbScore) {
    // @ts-expect-error The public map has no mutators.
    table.getDataMap().clear()
    // @ts-expect-error The public list has no mutators.
    table.getDataList().pop()
    // @ts-expect-error List-mode tables also expose a read-only container.
    scores.getDataList().splice(0, 1)
}
