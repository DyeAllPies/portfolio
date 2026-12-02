source("../../R/analysis.R")
csv <- file.path("..", "..", "..", "..", "analytics", "results.csv")
orders <- load_orders(csv)

test_that("order and patient counts", {
  expect_equal(nrow(orders), 400)
  expect_equal(length(unique(orders$patient_id)), 80)
})

test_that("miss count and rate", {
  expect_equal(sum(orders$miss), 180)
  expect_equal(mean(orders$miss), 0.45)
})

test_that("first order turnaround", {
  expect_equal(orders$tat_min[1], 264)
})

test_that("per-unit miss counts", {
  m <- miss_by_unit(orders)
  get <- function(u) m[m$care_unit == u, ]
  expect_equal(c(get("Emergency")$misses, get("Emergency")$n), c(30, 106))
  expect_equal(c(get("Inpatient")$misses, get("Inpatient")$n), c(19, 83))
  expect_equal(c(get("Outpatient")$misses, get("Outpatient")$n), c(131, 211))
})

test_that("within-target shares match expected.md", {
  within <- function(d) round(100 * mean(!d$miss), 1)
  expect_equal(within(orders[orders$care_unit == "Emergency", ]), 71.7)
  expect_equal(within(orders[orders$care_unit == "Inpatient", ]), 77.1)
  expect_equal(within(orders[orders$care_unit == "Outpatient", ]), 37.9)
  expect_equal(within(orders), 55.0)
})

test_that("bootstrap is deterministic and contains the median", {
  a <- median_tat_ci(orders$tat_min)
  b <- median_tat_ci(orders$tat_min)
  expect_identical(a, b)
  expect_true(a[["lower"]] <= a[["median"]] && a[["median"]] <= a[["upper"]])
})

test_that("odds ratio direction", {
  or <- odds_ratios(unit_model(orders))
  expect_gt(or$OR[or$term == "care_unitOutpatient"], 1)
})

test_that("parse_ts keeps the offset", {
  expect_equal(parse_ts("2026-11-10T07:54:00-03:00"),
               as.POSIXct("2026-11-10 10:54:00", tz = "UTC"))
})

test_that("is_weekend uses the date in the string's own offset", {
  expect_true(is_weekend("2026-11-07T22:30:00-03:00"))
  expect_false(is_weekend("2026-11-06T22:30:00-03:00"))
})
