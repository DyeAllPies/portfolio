# Analysis helpers for the turnaround report. Base R only.

TARGET <- c(Emergency = 60, Inpatient = 180)
TARGET_DEFAULT <- 240

target_for <- function(unit) {
  t <- unname(TARGET[unit])
  t[is.na(t)] <- TARGET_DEFAULT
  t
}

# ISO 8601 with a colon in the offset -> POSIXct instant (UTC).
parse_ts <- function(x) {
  as.POSIXct(sub("([+-][0-9]{2}):([0-9]{2})$", "\\1\\2", x),
             format = "%Y-%m-%dT%H:%M:%S%z", tz = "UTC")
}

# Weekend by the date as written in the timestamp's own offset (no UTC conversion).
is_weekend <- function(x) {
  format(as.Date(substr(x, 1, 10)), "%u") %in% c("6", "7")
}

load_orders <- function(path) {
  r <- read.csv(path, stringsAsFactors = FALSE)
  n_res <- table(r$order_id)
  first <- r[!duplicated(r$order_id), ]
  collected <- parse_ts(first$collected_at)
  resulted <- parse_ts(first$resulted_at)
  tat <- floor(as.numeric(difftime(resulted, collected, units = "mins")))
  target <- target_for(first$care_unit)
  data.frame(
    order_id = first$order_id,
    patient_id = first$patient_id,
    care_unit = first$care_unit,
    panel = ifelse(as.integer(n_res[first$order_id]) == 3, "CBC", "Glucose"),
    weekend = as.integer(is_weekend(first$collected_at)),
    tat_min = tat,
    target_min = target,
    miss = tat > target,
    stringsAsFactors = FALSE
  )
}

miss_by_unit <- function(orders) {
  do.call(rbind, lapply(sort(unique(orders$care_unit)), function(u) {
    d <- orders[orders$care_unit == u, ]
    k <- sum(d$miss)
    ci <- binom.test(k, nrow(d))$conf.int
    data.frame(care_unit = u, n = nrow(d), misses = k, rate = k / nrow(d),
               lower = ci[1], upper = ci[2], stringsAsFactors = FALSE)
  }))
}

median_tat_ci <- function(x, B = 2000, seed = 42) {
  set.seed(seed)
  meds <- replicate(B, median(sample(x, length(x), replace = TRUE)))
  ci <- unname(quantile(meds, c(0.025, 0.975)))
  c(median = median(x), lower = ci[1], upper = ci[2])
}

unit_model <- function(orders) {
  orders$care_unit <- relevel(factor(orders$care_unit), ref = "Emergency")
  orders$panel <- factor(orders$panel)
  glm(miss ~ care_unit + panel + weekend, family = binomial, data = orders)
}

odds_ratios <- function(fit) {
  ci <- suppressMessages(confint(fit))
  out <- data.frame(term = names(coef(fit)), OR = exp(coef(fit)),
                    lower = exp(ci[, 1]), upper = exp(ci[, 2]),
                    row.names = NULL, stringsAsFactors = FALSE)
  out[out$term != "(Intercept)", ]
}
